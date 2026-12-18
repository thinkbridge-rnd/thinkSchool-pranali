using QuotesApi.Models;

namespace QuotesApi.Services;

// The use cases the collection endpoints can call.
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

// What went wrong; the endpoint turns each one into an HTTP status code.
public enum CollectionError
{
    InvalidInput,
    CollectionNotFound,
    QuoteNotFound,
    ItemNotFound,
    RuleViolation,
    ConcurrencyConflict
}

// Either a collection (success) or an error with a message.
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
