using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Services;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests.Api;

// How POST /api/quotes records the QuoteCreated event: in the outbox, in the same transaction as
// the quote. The request itself publishes nothing.
public sealed class QuoteCreatedPublishingTests
{
    private static readonly object ValidQuote = new { author = "Ada", text = "Hello there" };

    [Fact]
    public async Task PostQuote_ValidRequest_SavesOneQuoteAndOneOutboxRowAndPublishesNothing()
    {
        var now = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var publisher = new FakePublisher();
        await using var factory = new QuotesApiFactory(publisher);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(new FixedClock(now));
            }));
        using var client = CreateWriter(app, userId: "7");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal($"/api/quotes/{id}", response.Headers.Location?.OriginalString);

        var (quotes, outbox) = await StoredAsync(app);
        Assert.Equal(id, Assert.Single(quotes).Id);
        var row = Assert.Single(outbox);
        Assert.NotEqual(Guid.Empty, row.EventId);
        Assert.Equal(nameof(QuoteCreatedEvent), row.Type);
        Assert.Equal(id, row.QuoteId);
        Assert.Equal(now.UtcDateTime, row.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, row.CreatedAtUtc.Kind);
        Assert.Equal(now.UtcDateTime, row.NextAttemptAtUtc);
        Assert.Null(row.SentAtUtc);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastError);
        Assert.Null(row.LockId);
        Assert.Null(row.LockedUntilUtc);

        // The payload is what a consumer will receive, so it is read the way a consumer reads it.
        var stored = QuoteCreatedEventReader.Read(
            row.EventId.ToString(), BinaryData.FromString(row.Payload));
        Assert.Equal(new QuoteCreatedEvent(row.EventId, id, "7", now), stored);

        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task PostQuote_TwoQuotes_GetDifferentEventIds()
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);

        using var first = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        using var second = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        var (_, outbox) = await StoredAsync(factory);
        Assert.Equal(2, outbox.Select(row => row.EventId).Distinct().Count());
    }

    [Fact]
    public async Task PostQuote_InvalidBody_Returns400AndStoresNothing()
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "a", text = "Hello there" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNothingStoredAsync(factory);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401AndStoresNothing()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertNothingStoredAsync(factory);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403AndStoresNothing()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.read");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNothingStoredAsync(factory);
    }

    // A trigger makes one of the two inserts fail. With the outbox insert failing, the quote has
    // already been saved inside the transaction, so this shows that it is rolled back.
    [Theory]
    [InlineData("CREATE TRIGGER fail BEFORE INSERT ON Quotes BEGIN SELECT RAISE(ABORT, 'boom'); END")]
    [InlineData("CREATE TRIGGER fail BEFORE INSERT ON OutboxMessages BEGIN SELECT RAISE(ABORT, 'boom'); END")]
    public async Task PostQuote_SavingEitherRowFails_Returns500AndCommitsNeither(string createTrigger)
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory); // starts the app, so the tables exist
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            await db.Database.ExecuteSqlRawAsync(createTrigger);
        }

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await AssertNothingStoredAsync(factory);
    }

    [Fact]
    public async Task DeleteQuote_KeepsItsUnsentEventWithoutTheQuoteId()
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);
        using var created = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        using var deleted = await client.DeleteAsync(created.Headers.Location);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var (quotes, outbox) = await StoredAsync(factory);
        Assert.Empty(quotes);
        Assert.Null(Assert.Single(outbox).QuoteId);
    }

    // Reads through a new scope, so this is what the database holds.
    private static async Task<(List<Quote> Quotes, List<OutboxMessage> Outbox)> StoredAsync(
        WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return (await db.Quotes.ToListAsync(), await db.OutboxMessages.ToListAsync());
    }

    private static async Task AssertNothingStoredAsync(WebApplicationFactory<Program> app)
    {
        var (quotes, outbox) = await StoredAsync(app);
        Assert.Empty(quotes);
        Assert.Empty(outbox);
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
}
