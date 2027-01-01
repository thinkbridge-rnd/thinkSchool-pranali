using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Messaging;

// Publishes the events waiting in the outbox. One call to RunOnceAsync is one pass over the table.
//
// A row is pending until SentAtUtc is set, and that happens only after publishing succeeds. So a
// failed publish, a shutdown or a crash leaves the row pending, and a later pass publishes it again
// with the same EventId. Delivery is at-least-once, NOT exactly-once: consumers must expect repeats.
//
// Only ONE relay may run against a database. Rows are not claimed, so two relays would both
// publish them.
public sealed class OutboxRelay(
    QuotesDbContext db,
    IQuoteEventPublisher publisher,
    IClock clock,
    ILogger<OutboxRelay> logger)
{
    public async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        // All pending rows, oldest first. There is no batch limit, so rows that keep failing
        // cannot keep newer rows from being tried.
        var pending = await db.OutboxMessages
            .Where(message => message.SentAtUtc == null)
            .OrderBy(message => message.Id)
            .ToListAsync(stoppingToken);

        foreach (var message in pending)
        {
            stoppingToken.ThrowIfCancellationRequested();

            try
            {
                await publisher.PublishQuoteCreatedAsync(ReadPayload(message), stoppingToken);
            }
            // A publish cancelled by shutdown is not caught: it leaves this method, and the row
            // stays pending because its outcome is unknown.
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(
                    exception,
                    "Event {EventId} was not published; it stays pending and will be tried again",
                    message.EventId);
                continue;
            }

            // Reached only when publishing succeeded, so it is recorded even during shutdown.
            // If this save fails, the row stays pending and the event is published again.
            message.SentAtUtc = clock.UtcNow.UtcDateTime;
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    // The stored event, or an exception. A row that fails these checks is never published.
    private static QuoteCreatedEvent ReadPayload(OutboxMessage row)
    {
        if (row.Type != nameof(QuoteCreatedEvent))
            throw new InvalidQuoteCreatedEventException($"Unknown event type '{row.Type}'.");

        var quoteCreated = QuoteCreatedEventReader.Read(
            row.EventId.ToString(), BinaryData.FromString(row.Payload));

        if (quoteCreated.EventId != row.EventId)
            throw new InvalidQuoteCreatedEventException("The payload's eventId differs from the row's.");

        return quoteCreated;
    }
}
