namespace QuotesApi.Models;

// A record that one subscription has finished with one message. The database key is
// (SubscriptionName, MessageId), so each subscription can record a message only once.
public class ProcessedMessage
{
    public string SubscriptionName { get; set; } = string.Empty;

    public string MessageId { get; set; } = string.Empty;

    public DateTimeOffset ProcessedAt { get; set; }
}
