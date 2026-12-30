namespace QuotesApi.Messaging;

// The message published to the topic after a quote has been saved. It is sent as camelCase JSON,
// so consumers must read it with JsonSerializerOptions.Web.
public sealed record QuoteCreatedEvent(
    int QuoteId,
    string CreatedByUserId,
    DateTimeOffset OccurredAt)
{
    // The Service Bus MessageId. It depends only on the quote, so publishing the same quote again
    // gives the same ID, and a consumer can recognise the repeat.
    public static string MessageIdFor(int quoteId) => $"quote-created-{quoteId}";
}
