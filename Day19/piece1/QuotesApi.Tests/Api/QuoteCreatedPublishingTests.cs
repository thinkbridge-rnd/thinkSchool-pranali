using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests.Api;

// How POST /api/quotes publishes the QuoteCreated event.
public sealed class QuoteCreatedPublishingTests
{
    private static readonly object ValidQuote = new { author = "Ada", text = "Hello there" };

    [Fact]
    public async Task PostQuote_ValidRequest_PublishesOneEventForTheSavedQuote()
    {
        var now = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        WebApplicationFactory<Program>? running = null;
        var savedWhenPublished = false;
        var publisher = new FakePublisher((quoteCreated, _) =>
        {
            // A new scope, so this reads the database and not the request's tracked objects.
            using var scope = running!.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            savedWhenPublished = db.Quotes.Any(q => q.Id == quoteCreated.QuoteId);
            return Task.CompletedTask;
        });
        await using var factory = new QuotesApiFactory(publisher);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FixedClock(now));
            }));
        running = app;
        using var client = CreateWriter(app, userId: "7");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal($"/api/quotes/{id}", response.Headers.Location?.OriginalString);
        var published = Assert.Single(publisher.Published);
        Assert.Equal(id, published.QuoteId);
        Assert.Equal("7", published.CreatedByUserId);
        Assert.Equal(now, published.OccurredAt);
        Assert.True(savedWhenPublished);
    }

    [Fact]
    public async Task PostQuote_InvalidBody_Returns400AndPublishesNothing()
    {
        var publisher = new FakePublisher();
        await using var factory = new QuotesApiFactory(publisher);
        using var client = CreateWriter(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "a", text = "Hello there" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401AndPublishesNothing()
    {
        var publisher = new FakePublisher();
        await using var factory = new QuotesApiFactory(publisher);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403AndPublishesNothing()
    {
        var publisher = new FakePublisher();
        await using var factory = new QuotesApiFactory(publisher);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.read");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PostQuote_SaveFails_PublishesNothing()
    {
        var publisher = new FakePublisher();
        await using var factory = new QuotesApiFactory(publisher);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<IQuoteRepository>();
                services.AddScoped<IQuoteRepository, RepositoryThatCannotSave>();
            }));
        using var client = CreateWriter(app);

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PostQuote_PublishFails_Returns201KeepsTheQuoteAndLogsTheError()
    {
        var publisher = new FakePublisher((_, _) =>
            Task.FromException(new InvalidOperationException("Service Bus is unavailable.")));

        var error = await AssertQuoteIsCreatedAsync(publisher);

        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public async Task PostQuote_PublishNeverFinishes_Returns201AfterTheTimeLimit()
    {
        // Ignores its token, so only the endpoint's own limit can end the wait.
        var publisher = new FakePublisher((_, _) => Wait.Signal().Task);

        var error = await AssertQuoteIsCreatedAsync(publisher);

        Assert.IsAssignableFrom<OperationCanceledException>(error);
    }

    // Posts a quote whose publish goes wrong, and returns the exception the endpoint logged.
    private static async Task<Exception?> AssertQuoteIsCreatedAsync(FakePublisher publisher)
    {
        await using var factory = new QuotesApiFactory(publisher);
        var endpointLog = new RecordingLogger<object>();
        await using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ServiceBus:PublishTimeout", "00:00:00.200");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ILoggerFactory>();
                services.AddSingleton<ILoggerFactory>(new RecordingLoggerFactory(
                    typeof(QuoteEndpointExtensions).FullName!, endpointLog));
            });
        });
        using var client = CreateWriter(app);

        using var response = await client
            .PostAsJsonAsync("/api/quotes", ValidQuote)
            .WaitAsync(Wait.Limit);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        using var stored = await client.GetAsync($"/api/quotes/{id}");
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        var entry = Assert.Single(endpointLog.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal<object?>(id, entry.QuoteId);
        return entry.Exception;
    }

    // A client signed in with permission to write quotes.
    private static HttpClient CreateWriter(WebApplicationFactory<Program> app, string userId = "1")
    {
        var client = app.CreateClient(); // starts the app and runs the migrations
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer(userId, "quotes.write");
        return client;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class RepositoryThatCannotSave : IQuoteRepository
    {
        public Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The database is unavailable.");

        public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<List<Quote>> GetQuotesAsync(int page, int size, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
