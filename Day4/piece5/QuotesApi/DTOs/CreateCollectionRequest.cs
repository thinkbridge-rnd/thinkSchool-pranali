namespace QuotesApi.DTOs;

/// <summary>Information needed to create a collection. The owner is the signed-in user.</summary>
public sealed record CreateCollectionRequest(string? Name);
