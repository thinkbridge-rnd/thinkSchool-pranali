using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Services;

public class CollectionService(
    ICollectionRepository collections,
    IQuoteRepository quotes,
    IClock clock,
    ILogger<CollectionService> logger) : ICollectionService
{
    private const int SqlitePrimaryKeyConstraint = 1555;

    public async Task<CollectionResult> CreateAsync(
        string? name, int ownerId, CancellationToken cancellationToken)
    {
        if (name is null)
        {
            return CollectionResult.Failure(
                CollectionError.InvalidName,
                "Name must contain between 3 and 80 characters after trimming.");
        }

        Collection collection;
        try
        {
            collection = new Collection(name, ownerId);
        }
        catch (ArgumentException)
        {
            return CollectionResult.Failure(
                CollectionError.InvalidName,
                "Name must contain between 3 and 80 characters after trimming.");
        }

        await collections.AddAsync(collection, cancellationToken);
        logger.LogInformation("Created collection {CollectionId}", collection.Id);
        return CollectionResult.Success(collection);
    }

    public async Task<CollectionResult> AddItemAsync(
        int collectionId, int quoteId, CancellationToken cancellationToken)
    {
        if (quoteId <= 0)
        {
            return CollectionResult.Failure(
                CollectionError.InvalidQuoteId, "Quote ID must be positive.");
        }

        var collection = await collections.GetByIdAsync(collectionId, cancellationToken);
        if (collection is null)
        {
            return CollectionResult.Failure(
                CollectionError.CollectionNotFound, "Collection not found.");
        }

        var quote = await quotes.GetByIdAsync(quoteId, cancellationToken);
        if (quote is null)
        {
            return CollectionResult.Failure(
                CollectionError.QuoteNotFound, "Quote not found.");
        }

        try
        {
            collection.AddItem(quoteId, clock.UtcNow);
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
        if (quoteId <= 0)
        {
            return CollectionResult.Failure(
                CollectionError.InvalidQuoteId, "Quote ID must be positive.");
        }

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
            logger.LogWarning(
                exception, "Concurrent duplicate item in collection {CollectionId}", collection.Id);
            return CollectionResult.Failure(
                CollectionError.ConcurrencyConflict,
                "The collection changed while processing the request. Please try again.");
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqlException { Number: 2601 or 2627 } &&
            exception.Entries.Any(entry => entry.Entity is CollectionItem))
        {
            // 2601 and 2627 are SQL Server's unique-index and unique-constraint violations.
            logger.LogWarning(
                exception, "Concurrent duplicate item in collection {CollectionId}", collection.Id);
            return CollectionResult.Failure(
                CollectionError.ConcurrencyConflict,
                "The collection changed while processing the request. Please try again.");
        }
    }
}
