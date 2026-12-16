namespace QuotesApi.Models;

public sealed class CollectionItem
{
    internal CollectionItem(int quoteId, DateTimeOffset addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; }

    public DateTimeOffset AddedAt { get; }
}
