using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.CircuitBreaker;
using Polly.Registry;
using QuotesApi.Extensions;

namespace QuotesApi.Caching;

// Puts the Redis resilience pipeline around another IDistributedCache (RedisCache in the app).
// It holds no caching logic: keys, values and options pass through unchanged.
public sealed class ResilientDistributedCache(
    IDistributedCache inner,
    ResiliencePipelineProvider<string> pipelines,
    ILogger<ResilientDistributedCache> logger) : IDistributedCache, IDisposable
{
    private readonly ResiliencePipeline _pipeline =
        pipelines.GetPipeline(ResilienceExtensions.RedisPipeline);

    // "Get" is the only operation name the pipeline retries.
    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
        ExecuteAsync(ResilienceExtensions.RedisGetOperation, t => inner.GetAsync(key, t), token);

    public Task SetAsync(
        string key,
        byte[] value,
        DistributedCacheEntryOptions options,
        CancellationToken token = default) =>
        ExecuteAsync("Set", async t =>
        {
            await inner.SetAsync(key, value, options, t);
            return true;
        }, token);

    public Task RefreshAsync(string key, CancellationToken token = default) =>
        ExecuteAsync("Refresh", async t =>
        {
            await inner.RefreshAsync(key, t);
            return true;
        }, token);

    public Task RemoveAsync(string key, CancellationToken token = default) =>
        ExecuteAsync("Remove", async t =>
        {
            await inner.RemoveAsync(key, t);
            return true;
        }, token);

    // The synchronous members are not protected. Neither HybridCache nor this app calls them.
    public byte[]? Get(string key) => inner.Get(key);

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
        inner.Set(key, value, options);

    public void Refresh(string key) => inner.Refresh(key);

    public void Remove(string key) => inner.Remove(key);

    public void Dispose() => (inner as IDisposable)?.Dispose();

    private async Task<T> ExecuteAsync<T>(
        string operation,
        Func<CancellationToken, Task<T>> call,
        CancellationToken cancellationToken)
    {
        var context = ResilienceContextPool.Shared.Get(operation, cancellationToken);

        try
        {
            return await _pipeline.ExecuteAsync(
                async attempt => await WaitForAsync(
                    call(attempt.CancellationToken), attempt.CancellationToken),
                context);
        }
        catch (BrokenCircuitException)
        {
            logger.LogWarning("Redis {Operation} rejected: the circuit is open", operation);
            throw;
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    // The Redis client can ignore the token, so the timeout works by no longer waiting. The
    // operation itself may carry on; its exception is still observed here.
    private static Task<T> WaitForAsync<T>(Task<T> operation, CancellationToken token)
    {
        _ = operation.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return operation.WaitAsync(token);
    }
}
