namespace QuotesApi.Models;

// The audit log of quote-created events. It keeps its own copy of the values and has no foreign
// key to Quotes, so an entry stays after its quote is deleted.
public class AuditEntry
{
    public int Id { get; set; }

    public int QuoteId { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;

    public string MessageId { get; set; } = string.Empty;

    // When the quote was created, taken from the event.
    public DateTimeOffset OccurredAt { get; set; }

    // When the audit handler stored this entry.
    public DateTimeOffset RecordedAt { get; set; }
}
