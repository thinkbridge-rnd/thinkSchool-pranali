using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Services;

// Loads the aggregate, asks it to change, saves it, and reports errors as results.
public class CollectionService(
    ICollectionRepository collections,
    IQuoteRepository quotes,
    ILogger<CollectionService> logger) : ICollectionService
{
    // SQLite error code for a duplicate primary key.
    private const int SqlitePrimaryKeyConstraint = 1555;

    public Task<Collection?> GetAsync(int collectionId, CancellationToken cancellationToken) =>
        collections.GetByIdAsync(collectionId, cancellationToken);

    public async Task<CollectionResult> CreateAsync(
        string? name, int ownerId, CancellationToken cancellationToken)
    {
        Collection collection;
        try
        {
            // The constructor checks the name and owner rules.
            collection = new Collection(name, ownerId);
        }
        catch (ArgumentException exception)
        {
            return CollectionResult.Failure(CollectionError.InvalidInput, exception.Message);
        }

        await collections.AddAsync(collection, cancellationToken);
        logger.LogInformation("Created collection {CollectionId}", collection.Id);
        return CollectionResult.Success(collection);
    }

    public async Task<CollectionResult> AddItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken)
    {
        var collection = await collections.GetByIdAsync(collectionId, cancellationToken);
        if (collection is null)
        {
            return CollectionResult.Failure(
                CollectionError.CollectionNotFound, "Collection not found.");
        }

        // Only quotes that exist can be added.
        var quote = await quotes.GetByIdAsync(quoteId, cancellationToken);
        if (quote is null)
        {
            return CollectionResult.Failure(
                CollectionError.QuoteNotFound, "Quote not found.");
        }

        try
        {
            // The aggregate checks "no duplicates" and "max 50 items".
            collection.AddItem(quoteId);
        }
        catch (InvalidOperationException exception)
        {
            return CollectionResult.Failure(CollectionError.RuleViolation, exception.Message);
        }

        var conflict = await SaveChangesAsync(collection, cancellationToken);
        if (conflict is not null)
        {
            return conflict;
        }

        logger.LogInformation(
            "Added quote {QuoteId} to collection {CollectionId}", quoteId, collectionId);
        return CollectionResult.Success(collection);
    }

    public async Task<CollectionResult> RemoveItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken)
    {
        var collection = await collections.GetByIdAsync(collectionId, cancellationToken);
        if (collection is null)
        {
            return CollectionResult.Failure(
                CollectionError.CollectionNotFound, "Collection not found.");
        }

        try
        {
            collection.RemoveItem(quoteId);
        }
        catch (KeyNotFoundException)
        {
            return CollectionResult.Failure(
                CollectionError.ItemNotFound, "Quote is not in this collection.");
        }

        var conflict = await SaveChangesAsync(collection, cancellationToken);
        if (conflict is not null)
        {
            return conflict;
        }

        logger.LogInformation(
            "Removed quote {QuoteId} from collection {CollectionId}", quoteId, collectionId);
        return CollectionResult.Success(collection);
    }

    // Saves; if another request changed the same collection first, returns a conflict.
    private async Task<CollectionResult?> SaveChangesAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        try
        {
            await collections.UpdateAsync(collection, cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // The Version number changed since we loaded the collection.
            logger.LogWarning(
                exception, "Concurrent change to collection {CollectionId}", collection.Id);
            return CollectionResult.Failure(
                CollectionError.ConcurrencyConflict,
                "The collection changed while processing the request. Please try again.");
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqliteException { SqliteExtendedErrorCode: SqlitePrimaryKeyConstraint } &&
            exception.Entries.Any(entry => entry.Entity is CollectionItem))
        {
            // Two requests added the same quote at the same moment; the database key stopped the second.
            logger.LogWarning(
                exception, "Concurrent duplicate item in collection {CollectionId}", collection.Id);
            return CollectionResult.Failure(
                CollectionError.ConcurrencyConflict,
                "The collection changed while processing the request. Please try again.");
        }
    }
}
