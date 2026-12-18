namespace QuotesApi.DTOs;

// What the API returns for a collection.
public sealed record CollectionResponse(
    int Id,
    string Name,
    int OwnerId,
    IReadOnlyList<CollectionItemResponse> Items);

// One item inside the returned collection.
public sealed record CollectionItemResponse(int QuoteId, DateTimeOffset AddedAt);
