using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi.Extensions;
using QuotesApi.BackgroundJobs;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests.Api;

// How the quote API and the background job work together.
public sealed class QuoteNotificationApiTests
{
    private static readonly object ValidQuote = new { author = "Ada", text = "Hello there" };

    private readonly RecordingJobQueue _queue = new();

    [Fact]
    public async Task PostQuote_InvalidBody_Returns400AndQueuesNothing()
    {
        await using var factory = new QuotesApiFactory();
        await using var app = WithRecorders(factory);
        using var client = CreateWriter(app);

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "a", text = "Hello there" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_queue.Attempts);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401AndQueuesNothing()
    {
        await using var factory = new QuotesApiFactory();
        await using var app = WithRecorders(factory);
        using var client = app.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_queue.Attempts);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403AndQueuesNothing()
    {
        await using var factory = new QuotesApiFactory();
        await using var app = WithRecorders(factory);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.read");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_queue.Attempts);
    }

    [Fact]
    public async Task PostQuote_ValidRequest_SendsNotificationForTheStoredQuote()
    {
        var received = new TaskCompletionSource<Quote>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new FakeSender((quote, _) =>
        {
            received.TrySetResult(quote);
            return Task.CompletedTask;
        });
        await using var factory = new QuotesApiFactory(sender);
        await using var app = WithRecorders(factory);
        using var client = CreateWriter(app);
        // An earlier quote, so that the new one does not have the first ID by chance.
        var earlierId = await SeedQuoteAsync(app);

        var createdId = await CreateQuoteAsync(client, "Grace", "The quote to announce");

        var notified = await received.Task.WaitAsync(Wait.Limit);
        Assert.NotEqual(earlierId, createdId);
        Assert.Equal([(createdId, true)], _queue.Attempts);
        Assert.Equal(createdId, notified.Id);

        using var scope = app.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .Quotes.FindAsync(createdId);
        Assert.NotNull(stored);
        Assert.Equal("Grace", stored.Author);
        Assert.Equal("The quote to announce", stored.Text);
        Assert.Equal(stored.Author, notified.Author);
        Assert.Equal(stored.Text, notified.Text);
        Assert.Equal(stored.CreatedByUserId, notified.CreatedByUserId);
    }

    [Fact]
    public async Task PostQuote_QueueFull_Returns201AndKeepsTheQuote()
    {
        var release = Wait.Signal();
        var sender = new FakeSender((_, token) => release.Task.WaitAsync(token));
        await using var factory = new QuotesApiFactory(sender);
        var endpointLog = new RecordingLogger<object>();
        await using var app = WithRecorders(factory, new RecordingLoggerFactory(
            typeof(QuoteEndpointExtensions).FullName!, endpointLog));
        using var client = CreateWriter(app);
        var seededId = await SeedQuoteAsync(app);

        try
        {
            // The worker takes this job and is held in the sender, so it takes no more.
            Assert.True(_queue.TryEnqueue(new QuoteCreatedJob(seededId)));
            await sender.FirstStarted.Task.WaitAsync(Wait.Limit);
            for (var i = 0; i < BackgroundJobQueue.Capacity; i++)
                Assert.True(_queue.TryEnqueue(new QuoteCreatedJob(seededId)));

            var createdId = await CreateQuoteAsync(client, "Ada", "Created while the queue is full");

            Assert.Equal((createdId, false), _queue.Attempts[^1]);
            // The endpoint says which quote will get no notification.
            var warning = Assert.Single(endpointLog.Entries, entry => entry.Level >= LogLevel.Warning);
            Assert.Equal(LogLevel.Warning, warning.Level);
            Assert.Equal<object?>(createdId, warning.QuoteId);
            Assert.Equal(BackgroundJobQueue.Capacity, _queue.Count);
            using var stored = await client.GetAsync($"/api/quotes/{createdId}");
            Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        }
        finally
        {
            // Lets the worker empty the queue, so that the app can stop quickly.
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task DeleteQuote_BeforeItsJobRuns_SkipsItsNotification()
    {
        // A new database numbers the quotes 1, 2, 3.
        var release = Wait.Signal();
        var sender = new FakeSender((_, token) => release.Task.WaitAsync(token)) { SignalOnSentId = 3 };
        await using var factory = new QuotesApiFactory(sender);
        await using var app = WithRecorders(factory);
        using var client = CreateWriter(app);

        // The first job holds the worker, so the next two are still waiting when one is deleted.
        var first = await CreateQuoteAsync(client, "Ada", "First quote");
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);
        var deleted = await CreateQuoteAsync(client, "Ada", "Deleted quote");
        var last = await CreateQuoteAsync(client, "Ada", "Last quote");
        using var response = await client.DeleteAsync($"/api/quotes/{deleted}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        release.SetResult();

        await sender.Signalled.Task.WaitAsync(Wait.Limit);
        Assert.Equal([1, 2, 3], [first, deleted, last]);
        Assert.Equal([first, last], sender.Sent);
        Assert.Equal([first, last], sender.Started);
    }

    // The same app, with a queue (and optionally a log) the test can look into.
    // Dispose it with the factory.
    private WebApplicationFactory<Program> WithRecorders(
        QuotesApiFactory factory, ILoggerFactory? loggers = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IBackgroundJobQueue>();
            services.AddSingleton<IBackgroundJobQueue>(_queue);
            if (loggers is not null)
            {
                services.RemoveAll<ILoggerFactory>();
                services.AddSingleton(loggers);
            }
        }));

    // A client signed in as user 1 with permission to write quotes.
    private static HttpClient CreateWriter(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(); // starts the app and runs the migrations
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.write");
        return client;
    }

    // Stores a quote directly, so no job is queued for it.
    private static async Task<int> SeedQuoteAsync(WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var quote = new Quote { Author = "Ada", Text = "Seeded text", CreatedByUserId = "1" };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();
        return quote.Id;
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client, string author, string text)
    {
        using var response = await client
            .PostAsJsonAsync("/api/quotes", new { author, text })
            .WaitAsync(Wait.Limit);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }
}
