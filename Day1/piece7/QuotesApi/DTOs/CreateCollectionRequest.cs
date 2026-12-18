namespace QuotesApi.DTOs;

// Body for POST /api/collections. Nullable so missing values can be detected.
public sealed record CreateCollectionRequest(string? Name, int? OwnerId);
