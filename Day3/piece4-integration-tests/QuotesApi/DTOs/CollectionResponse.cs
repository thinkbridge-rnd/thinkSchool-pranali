namespace QuotesApi.DTOs;

/// <summary>A collection and the quotes it contains.</summary>
public sealed record CollectionResponse(
    int Id,
    string Name,
    string OwnerId,
    IReadOnlyList<CollectionItemResponse> Items);

/// <summary>A quote's membership in a collection.</summary>
public sealed record CollectionItemResponse(int QuoteId, DateTimeOffset AddedAt);
