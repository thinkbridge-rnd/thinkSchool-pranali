using Microsoft.Extensions.Caching.Hybrid;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Telemetry;

namespace QuotesApi.Caching;

// Read-through cache for one quote. HybridCache runs one load per key at a time,
// so concurrent requests for an uncached quote share one database query.
public sealed class QuoteCache(
    HybridCache cache,
    IServiceScopeFactory scopeFactory,
    QuotesApiTelemetry telemetry,
    ILogger<QuoteCache> logger)
{
    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(60),
        LocalCacheExpiration = TimeSpan.FromSeconds(30)
    };

    public async Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken)
    {
        var key = Key(id);

        // Set only if this request's factory runs.
        var loadedFromDatabase = false;

        var quote = await cache.GetOrCreateAsync(
            key,
            async token =>
            {
                loadedFromDatabase = true;
                telemetry.CacheMisses.Add(1);

                // A scope of its own: the load is shared and can outlive the request that started it.
                await using var scope = scopeFactory.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IQuoteRepository>();
                return await repository.GetByIdAsync(id, token);
            },
            EntryOptions,
            cancellationToken: cancellationToken);

        if (!loadedFromDatabase)
            telemetry.CacheHits.Add(1);

        return quote;
    }

    // Call after the database change has succeeded. A failure is logged, not thrown: the change
    // is already saved, and an error response would invite the client to repeat it.
    public async Task InvalidateAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(Key(id), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception,
                "Could not remove quote {QuoteId} from the cache; it may be stale until it expires",
                id);
        }
    }

    private static string Key(int id) => $"quote:{id}";
}
