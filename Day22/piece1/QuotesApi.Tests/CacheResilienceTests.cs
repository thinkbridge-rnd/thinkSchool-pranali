using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly.Registry;
using QuotesApi.Caching;
using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Telemetry;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// HybridCache and the quote endpoints, with the resilient wrapper over a fake Redis as L2.
public sealed class CacheResilienceTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    [Fact]
    public async Task GetQuote_RedisDown_IsServedFromTheDatabase_AndCircuitOpens()
    {
        var redis = new FakeRedis();
        redis.FailAlways();
        await using var factory = new QuotesApiFactory();
        await using var app = WithRedis(factory, redis);
        using var client = CreateWriter(app);
        var id = await CreateQuoteAsync(client);

        using var existing = await client.GetAsync($"/api/quotes/{id}");
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);

        // Uncached IDs reach Redis, and keep failing until the circuit opens.
        for (var missing = 1000; missing < 1005; missing++)
        {
            using var response = await client.GetAsync($"/api/quotes/{missing}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // With the circuit open, another read does not reach Redis and is still answered.
        var callsWhenOpen = redis.Calls;
        using var rejected = await client.GetAsync("/api/quotes/2000");
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        Assert.Equal(callsWhenOpen, redis.Calls);
    }

    [Fact]
    public async Task CreateAndDelete_InvalidationFails_StillSucceed()
    {
        var redis = new FakeRedis();
        redis.FailAlways();
        await using var factory = new QuotesApiFactory();
        await using var app = WithRedis(factory, redis);
        using var client = CreateWriter(app);

        var id = await CreateQuoteAsync(client);
        var quotes = await client.GetFromJsonAsync<List<Quote>>("/api/quotes?page=1&size=10");
        Assert.Equal(id, Assert.Single(quotes!).Id);

        using var deleted = await client.DeleteAsync($"/api/quotes/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        using var after = await client.GetAsync($"/api/quotes/{id}");
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task SecondRead_IsServedFromL1_WithoutCallingRedis()
    {
        var redis = new FakeRedis();
        await using var factory = new QuotesApiFactory();
        await using var app = WithRedis(factory, redis);
        using var client = CreateWriter(app);
        var id = await CreateQuoteAsync(client);

        using var first = await client.GetAsync($"/api/quotes/{id}");
        var callsAfterFirst = redis.Calls;
        using var second = await client.GetAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(callsAfterFirst, redis.Calls);
    }

    [Fact]
    public async Task ConcurrentReads_OfOneQuote_LoadItOnce()
    {
        var repository = new GatedRepository();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRedisResilience();
        services.AddSingleton<IDistributedCache>(provider => Wrap(provider, new FakeRedis()));
        services.AddHybridCache();
        services.AddSingleton<QuotesApiTelemetry>();
        services.AddSingleton<QuoteCache>();
        services.AddScoped<IQuoteRepository>(_ => repository);
        await using var provider = services.BuildServiceProvider();
        var cache = provider.GetRequiredService<QuoteCache>();

        var reads = Enumerable.Range(0, 20)
            .Select(_ => cache.GetByIdAsync(1, CancellationToken.None))
            .ToArray();
        repository.Gate.SetResult();
        var quotes = await Task.WhenAll(reads).WaitAsync(Wait.Limit);

        Assert.All(quotes, quote => Assert.Equal(1, quote!.Id));
        Assert.Equal(1, repository.Loads);
    }

    private static ResilientDistributedCache Wrap(IServiceProvider provider, IDistributedCache redis) =>
        new(redis,
            provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
            provider.GetRequiredService<ILogger<ResilientDistributedCache>>());

    // The test factory configures no Redis, so this adds the wrapper as the app would.
    private static WebApplicationFactory<Program> WithRedis(QuotesApiFactory factory, FakeRedis redis) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IDistributedCache>(provider => Wrap(provider, redis))));

    private static HttpClient CreateWriter(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.write");
        return client;
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Quote>())!.Id;
    }

    // Holds every load until the test opens the gate.
    private sealed class GatedRepository : IQuoteRepository
    {
        private int _loads;

        public int Loads => _loads;
        public TaskCompletionSource Gate { get; } = Wait.Signal();

        public async Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _loads);
            await Gate.Task;
            return new Quote { Id = id, Author = "Bob", Text = "Hello there", CreatedByUserId = "1" };
        }

        public Task<List<Quote>> GetQuotesAsync(int page, int size, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
