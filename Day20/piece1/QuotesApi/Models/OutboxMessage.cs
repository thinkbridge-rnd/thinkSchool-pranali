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

    // Null while the event is pending. Set only after publishing succeeded.
    public DateTime? SentAtUtc { get; set; }
}
