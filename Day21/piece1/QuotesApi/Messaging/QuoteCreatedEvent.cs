namespace QuotesApi.Messaging;

// The event for a newly saved quote. It is stored in the outbox with the quote and published to
// the topic later, as camelCase JSON, so consumers must read it with JsonSerializerOptions.Web.
//
// EventId is created once, with the event, and becomes the Service Bus MessageId. Publishing the
// stored event again therefore gives the same ID, and a consumer can recognise the repeat.
public sealed record QuoteCreatedEvent(
    Guid EventId,
    int QuoteId,
    string CreatedByUserId,
    DateTimeOffset OccurredAt);
