using QuotesApi.BackgroundJobs;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Messaging;

// Handles the "notifications" subscription's copy of an event: sends the notification once.
// It throws when the event could not be handled, so that the message can be delivered again.
//
// Delivery is at-least-once, NOT exactly-once. Sending and recording cannot share a transaction,
// so a notification is sent again if the app stops, or the save fails, between the two. Two
// consumers handling copies of one message at the same moment can also both send.
public sealed class NotificationHandler(
    QuotesDbContext db,
    IQuoteRepository repository,
    IQuoteNotificationSender sender,
    IClock clock,
    ILogger<NotificationHandler> logger)
{
    // Also part of the deduplication key, so it is fixed here and not read from configuration.
    public const string SubscriptionName = "notifications";

    public async Task HandleAsync(
        string messageId, QuoteCreatedEvent quoteCreated, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(quoteCreated);

        if (await db.WasProcessedAsync(SubscriptionName, messageId, cancellationToken))
        {
            LogDuplicate(messageId);
            return;
        }

        var quote = await repository.GetByIdAsync(quoteCreated.QuoteId, cancellationToken);
        if (quote is null)
        {
            // Retrying cannot bring the quote back, so the message is recorded as dealt with.
            logger.LogWarning(
                "Quote {QuoteId} no longer exists; no notification sent", quoteCreated.QuoteId);
        }
        else
        {
            // Send first and record second. The other order would avoid repeats, but would
            // lose the notification when sending fails.
            await sender.SendQuoteCreatedAsync(quote, cancellationToken);
        }

        var saved = await db.TrySaveAsProcessedAsync(
            new ProcessedMessage
            {
                SubscriptionName = SubscriptionName,
                MessageId = messageId,
                ProcessedAt = clock.UtcNow
            },
            cancellationToken);

        if (!saved)
            LogDuplicate(messageId);
    }

    private void LogDuplicate(string messageId) =>
        logger.LogInformation(
            "Duplicate skipped on {Subscription}: MessageId {MessageId} was already processed",
            SubscriptionName, messageId);
}
