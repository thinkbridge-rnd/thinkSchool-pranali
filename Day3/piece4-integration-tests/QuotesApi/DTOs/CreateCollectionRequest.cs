namespace QuotesApi.DTOs;

/// <summary>Information needed to create a collection. The owner comes from the token.</summary>
public sealed record CreateCollectionRequest(string? Name);
