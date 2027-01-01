using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public class CollectionRepository(
    QuotesDbContext db,
    ILogger<CollectionRepository> logger) : ICollectionRepository
{
    public async Task<Collection?> GetByIdAsync(
        int id, CancellationToken cancellationToken)
    {
        logger.LogInformation("Fetching collection with ID {CollectionId}", id);

        return await db.Collections
            .Include(collection => collection.Items)
            .FirstOrDefaultAsync(collection => collection.Id == id, cancellationToken);
    }

    public async Task<Collection> AddAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        await db.Collections.AddAsync(collection, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created collection with ID {CollectionId}", collection.Id);
        return collection;
    }

    public async Task UpdateAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        if (db.Entry(collection).State == EntityState.Detached)
        {
            throw new InvalidOperationException(
                "The collection must be loaded by this repository before it can be updated.");
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Updated collection with ID {CollectionId}", collection.Id);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var collection = await GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            logger.LogWarning("Collection with ID {CollectionId} not found", id);
            return false;
        }

        db.Collections.Remove(collection);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted collection with ID {CollectionId}", id);
        return true;
    }
}
