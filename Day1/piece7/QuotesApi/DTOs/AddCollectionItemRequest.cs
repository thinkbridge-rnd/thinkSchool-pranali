namespace QuotesApi.DTOs;

// Body for POST /api/collections/{id}/items. Nullable so a missing value can be detected.
public sealed record AddCollectionItemRequest(int? QuoteId);
