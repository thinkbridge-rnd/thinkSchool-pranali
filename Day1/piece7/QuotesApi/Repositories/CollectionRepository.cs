using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

// EF Core version of the collection repository.
public class CollectionRepository(QuotesDbContext db) : ICollectionRepository
{
    // Loads the collection together with its items.
    public async Task<Collection?> GetByIdAsync(
        int id, CancellationToken cancellationToken)
    {
        return await db.Collections
            .Include(collection => collection.Items)
            .FirstOrDefaultAsync(collection => collection.Id == id, cancellationToken);
    }

    public async Task<Collection> AddAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        await db.Collections.AddAsync(collection, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return collection;
    }

    // EF already tracks the loaded collection, so saving writes its changes.
    public async Task UpdateAsync(
        Collection collection, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
    }

    // Not used by an endpoint yet; the brief asks for it on the repository.
    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var collection = await GetByIdAsync(id, cancellationToken);
        if (collection is null)
        {
            return false;
        }

        db.Collections.Remove(collection);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
