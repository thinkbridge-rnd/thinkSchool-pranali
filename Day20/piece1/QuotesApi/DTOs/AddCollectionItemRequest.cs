namespace QuotesApi.DTOs;

/// <summary>The quote to add to a collection.</summary>
public sealed record AddCollectionItemRequest(int? QuoteId);
