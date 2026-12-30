namespace QuotesApi.Models;

// An event waiting to be published. It is saved in the same transaction as the change it
// describes, so both exist or neither does. A relay publishes it later.
public class OutboxMessage
{
    public int Id { get; set; }

    // The event's identity and its Service Bus MessageId. Set once, when the event is created,
    // so publishing the same row again is recognised as a repeat.
    public Guid EventId { get; set; }

    public string Type { get; set; } = string.Empty;

    // The event as JSON.
    public string Payload { get; set; } = string.Empty;

    // Null when the quote has been deleted. The event is still published.
    public int? QuoteId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    // The earliest time the relay may try to publish.
    public DateTime NextAttemptAtUtc { get; set; }

    // Null until publishing is confirmed.
    public DateTime? SentAtUtc { get; set; }

    // Publish attempts started.
    public int Attempts { get; set; }

    public string? LastError { get; set; }

    // Which claim owns the row, and until when. After that time another relay may claim it.
    public Guid? LockId { get; set; }

    public DateTime? LockedUntilUtc { get; set; }
}
