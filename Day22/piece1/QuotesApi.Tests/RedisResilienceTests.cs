using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Registry;
using Polly.Timeout;
using QuotesApi.Caching;
using QuotesApi.Extensions;
using StackExchange.Redis;

namespace QuotesApi.Tests;

// The app's Redis pipeline and wrapper, over a fake cache. No Redis server is needed.
public sealed class RedisResilienceTests
{
    private static readonly DistributedCacheEntryOptions AnyOptions = new();

    [Fact]
    public async Task Get_FailsOnce_IsRetriedAndSucceeds()
    {
        await using var redis = new Harness();
        redis.Fake.Store["key"] = [1, 2, 3];
        redis.Fake.Behaviour = call => call == 1 ? throw FakeRedis.Down() : Task.CompletedTask;

        var value = await redis.Cache.GetAsync("key");

        Assert.Equal([1, 2, 3], value);
        Assert.Equal(2, redis.Fake.Calls);
    }

    [Fact]
    public async Task Get_KeepsFailing_BacksOffExponentially()
    {
        await using var redis = new Harness();
        redis.Fake.FailAlways();

        await Assert.ThrowsAsync<RedisConnectionException>(() => redis.Cache.GetAsync("key"));

        // One attempt and two retries.
        Assert.Equal(3, redis.Fake.Calls);
        Assert.Equal([100L, 200L], redis.Logs.Containing("Redis retry").Select(e => (long)e.Values["DelayMs"]!));
    }

    [Theory]
    [InlineData("Set")]
    [InlineData("Remove")]
    [InlineData("Refresh")]
    public async Task ChangingOperation_Fails_IsNotRetried(string operation)
    {
        await using var redis = new Harness();
        redis.Fake.FailAlways();

        await Assert.ThrowsAsync<RedisConnectionException>(() => operation switch
        {
            "Set" => redis.Cache.SetAsync("key", [1], AnyOptions),
            "Remove" => redis.Cache.RemoveAsync("key"),
            _ => redis.Cache.RefreshAsync("key")
        });

        Assert.Equal(1, redis.Fake.Calls);
    }

    [Fact]
    public async Task SustainedFailure_OpensCircuit_AndRejectsCalls()
    {
        await using var redis = new Harness();

        await redis.OpenCircuitAsync();

        await Assert.ThrowsAsync<BrokenCircuitException>(() => redis.Cache.GetAsync("key"));
        await Assert.ThrowsAsync<BrokenCircuitException>(() => redis.Cache.RemoveAsync("key"));
        Assert.Equal(4, redis.Fake.Calls);
        Assert.Single(redis.Logs.Containing("circuit opened"));
        Assert.Equal(2, redis.Logs.Containing("rejected: the circuit is open").Length);
    }

    [Fact]
    public async Task AfterBreak_SuccessfulProbe_ClosesCircuit()
    {
        await using var redis = new Harness();
        await redis.OpenCircuitAsync();
        redis.Clock.EndBreak();

        redis.Fake.Behaviour = _ =>
        {
            // The trial call runs while the circuit is half-open.
            Assert.Single(redis.Logs.Containing("half-open"));
            Assert.Empty(redis.Logs.Containing("circuit closed"));
            return Task.CompletedTask;
        };
        await redis.Cache.GetAsync("key");

        Assert.Single(redis.Logs.Containing("circuit closed"));
    }

    [Fact]
    public async Task AfterBreak_FailedProbe_ReopensCircuit()
    {
        await using var redis = new Harness();
        await redis.OpenCircuitAsync();
        redis.Clock.EndBreak();

        await Assert.ThrowsAsync<RedisConnectionException>(() => redis.Cache.SetAsync("key", [1], AnyOptions));

        await Assert.ThrowsAsync<BrokenCircuitException>(() => redis.Cache.SetAsync("key", [1], AnyOptions));
        Assert.Equal(5, redis.Fake.Calls);
        Assert.Equal(2, redis.Logs.Containing("circuit opened").Length);
        Assert.Empty(redis.Logs.Containing("circuit closed"));
    }

    [Fact]
    public async Task HangingOperation_TimesOut_WithoutBeingStopped()
    {
        await using var redis = new Harness();
        var gate = redis.Fake.Hang();

        var exception = await Assert.ThrowsAsync<TimeoutRejectedException>(
            () => redis.Cache.SetAsync("key", [1], AnyOptions));

        Assert.Equal(TimeSpan.FromSeconds(1), exception.Timeout);
        // The caller stopped waiting; the operation itself is still running.
        Assert.Equal(1, redis.Fake.Running);
        gate.SetResult();
    }

    [Fact]
    public async Task RepeatedTimeouts_OpenCircuit()
    {
        await using var redis = new Harness();
        var gate = redis.Fake.Hang();

        var writes = Enumerable.Range(0, 4)
            .Select(_ => redis.Cache.SetAsync("key", [1], AnyOptions))
            .ToArray();
        foreach (var write in writes)
            await Assert.ThrowsAsync<TimeoutRejectedException>(() => write);

        await Assert.ThrowsAsync<BrokenCircuitException>(() => redis.Cache.SetAsync("key", [1], AnyOptions));
        gate.SetResult();
    }

    [Fact]
    public async Task Bulkhead_Full_RejectsTheNextCall_UntilOthersFinish()
    {
        await using var redis = new Harness();
        var gate = redis.Fake.Hang();

        var running = Enumerable.Range(0, 20)
            .Select(_ => redis.Cache.SetAsync("key", [1], AnyOptions))
            .ToArray();
        await Assert.ThrowsAsync<RateLimiterRejectedException>(
            () => redis.Cache.SetAsync("key", [1], AnyOptions));
        Assert.Equal(20, redis.Fake.Calls);

        gate.SetResult();
        await Task.WhenAll(running).WaitAsync(Wait.Limit);

        await redis.Cache.SetAsync("key", [1], AnyOptions);
        Assert.Equal(21, redis.Fake.Calls);
    }

    // Builds the app's own pipeline registration.
    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public Harness()
        {
            var services = new ServiceCollection();
            services.AddLogging(logging => logging.AddProvider(Logs));
            services.AddSingleton<TimeProvider>(Clock);
            services.AddRedisResilience();
            _provider = services.BuildServiceProvider();

            Cache = new ResilientDistributedCache(
                Fake,
                _provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
                _provider.GetRequiredService<ILogger<ResilientDistributedCache>>());
        }

        public FakeRedis Fake { get; } = new();
        public LogRecorder Logs { get; } = new();
        public ShiftableClock Clock { get; } = new();
        public ResilientDistributedCache Cache { get; }

        // Four failed writes (writes are not retried) open the circuit. Redis stays failing.
        public async Task OpenCircuitAsync()
        {
            Fake.FailAlways();
            for (var i = 0; i < 4; i++)
                await Assert.ThrowsAsync<RedisConnectionException>(() => Cache.SetAsync("key", [1], AnyOptions));
        }

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }
}

// An IDistributedCache whose behaviour each test chooses. Like a connecting Redis client,
// it ignores the cancellation token.
internal sealed class FakeRedis : IDistributedCache
{
    private int _calls;
    private int _running;

    public ConcurrentDictionary<string, byte[]> Store { get; } = new();

    // Gets the number of this call, starting at 1. It may throw or wait.
    public Func<int, Task> Behaviour { get; set; } = _ => Task.CompletedTask;

    public int Calls => _calls;
    public int Running => _running;

    public static RedisConnectionException Down() =>
        new(ConnectionFailureType.UnableToConnect, "Redis is down (fake)");

    public void FailAlways() => Behaviour = _ => throw Down();

    public TaskCompletionSource Hang()
    {
        var gate = Wait.Signal();
        Behaviour = _ => gate.Task;
        return gate;
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        await RunAsync();
        return Store.GetValueOrDefault(key);
    }

    public async Task SetAsync(
        string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    {
        await RunAsync();
        Store[key] = value;
    }

    public async Task RemoveAsync(string key, CancellationToken token = default)
    {
        await RunAsync();
        Store.TryRemove(key, out _);
    }

    public Task RefreshAsync(string key, CancellationToken token = default) => RunAsync();

    public byte[]? Get(string key) => throw new NotSupportedException();
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
    public void Refresh(string key) => throw new NotSupportedException();
    public void Remove(string key) => throw new NotSupportedException();

    private async Task RunAsync()
    {
        var call = Interlocked.Increment(ref _calls);
        Interlocked.Increment(ref _running);
        try
        {
            await Behaviour(call);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }
}

// Moves the breaker's clock forward, so no test waits for a break to end.
internal sealed class ShiftableClock : TimeProvider
{
    private TimeSpan _offset;

    public void EndBreak() => _offset += TimeSpan.FromMinutes(1);

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    public override long GetTimestamp() =>
        base.GetTimestamp() + (long)(_offset.TotalSeconds * TimestampFrequency);
}

internal sealed class LogRecorder : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<(string Message, IReadOnlyDictionary<string, object?> Values)> _entries = new();

    public (string Message, IReadOnlyDictionary<string, object?> Values)[] Containing(string text) =>
        [.. _entries.Where(e => e.Message.Contains(text, StringComparison.Ordinal))];

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var values = (state as IEnumerable<KeyValuePair<string, object?>> ?? [])
            .GroupBy(v => v.Key)
            .ToDictionary(g => g.Key, g => g.Last().Value);
        _entries.Enqueue((formatter(state, exception), values));
    }

    public void Dispose()
    {
    }
}
