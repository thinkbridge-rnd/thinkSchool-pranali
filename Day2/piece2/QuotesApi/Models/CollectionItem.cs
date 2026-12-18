namespace QuotesApi.Models;

// A record, so two items with the same values are equal.
public sealed record CollectionItem
{
    internal CollectionItem(int quoteId, DateTimeOffset addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; }

    public DateTimeOffset AddedAt { get; }
}
