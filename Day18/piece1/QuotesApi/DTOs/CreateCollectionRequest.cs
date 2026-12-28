namespace QuotesApi.DTOs;

/// <summary>Information needed to create a collection.</summary>
public sealed record CreateCollectionRequest(string? Name, int? OwnerId);
