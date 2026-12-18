namespace QuotesApi.Models;

// Value object: immutable, and a record so two items with the same values are equal.
public sealed record CollectionItem
{
    // Internal: only the Collection aggregate creates items.
    internal CollectionItem(int quoteId, DateTimeOffset addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public int QuoteId { get; }

    public DateTimeOffset AddedAt { get; }
}
