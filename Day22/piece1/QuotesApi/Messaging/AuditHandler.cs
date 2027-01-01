using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Messaging;

// Handles the "audit" subscription's copy of an event: stores one audit entry per message.
// It throws when the event could not be handled, so that the message can be delivered again.
public sealed class AuditHandler(
    QuotesDbContext db,
    IClock clock,
    ILogger<AuditHandler> logger)
{
    // Also part of the deduplication key, so it is fixed here and not read from configuration.
    public const string SubscriptionName = "audit";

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

        var now = clock.UtcNow;
        db.AuditEntries.Add(new AuditEntry
        {
            QuoteId = quoteCreated.QuoteId,
            CreatedByUserId = quoteCreated.CreatedByUserId,
            MessageId = messageId,
            OccurredAt = quoteCreated.OccurredAt,
            RecordedAt = now
        });

        // One save for both rows: the audit entry exists exactly when the message is recorded.
        var saved = await db.TrySaveAsProcessedAsync(
            new ProcessedMessage
            {
                SubscriptionName = SubscriptionName,
                MessageId = messageId,
                ProcessedAt = now
            },
            cancellationToken);

        if (!saved)
        {
            LogDuplicate(messageId);
            return;
        }

        logger.LogInformation(
            "Audit entry recorded for quote {QuoteId}, MessageId {MessageId}",
            quoteCreated.QuoteId, messageId);
    }

    private void LogDuplicate(string messageId) =>
        logger.LogInformation(
            "Duplicate skipped on {Subscription}: MessageId {MessageId} was already processed",
            SubscriptionName, messageId);
}
