using QuotesApi.Models;

namespace QuotesApi.Services;

public interface ICollectionService
{
    Task<Collection?> GetAsync(int collectionId, CancellationToken cancellationToken);

    Task<CollectionResult> CreateAsync(
        string? name, int ownerId, CancellationToken cancellationToken);

    Task<CollectionResult> AddItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken);

    Task<CollectionResult> RemoveItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken);
}

public enum CollectionError
{
    InvalidName,
    InvalidOwnerId,
    InvalidQuoteId,
    CollectionNotFound,
    QuoteNotFound,
    ItemNotFound,
    RuleViolation,
    ConcurrencyConflict
}

public sealed record CollectionResult(
    Collection? Collection,
    CollectionError? Error,
    string? Message)
{
    public static CollectionResult Success(Collection collection) =>
        new(collection, null, null);

    public static CollectionResult Failure(CollectionError error, string message) =>
        new(null, error, message);
}
