using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

// What adding a collection item returns when SQL Server, or the app itself, refuses it.
[Collection(SqlServerCollection.Name)]
public class CollectionConflictTests
{
    private readonly SqlServerFixture _sql;

    public CollectionConflictTests(SqlServerFixture sql) => _sql = sql;

    // The app sees that the item is already there, so the database is never asked.
    [Fact]
    public async Task AddItem_QuoteAlreadyInCollection_Returns409()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(client);
        (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await AddItemAsync(client, collectionId, quoteId);

        await ShouldBeConflictAsync(response, "The quote is already in this collection.");
    }

    // A request that read the collection before the item was saved gets past the app's check,
    // so only SQL Server's primary key can stop the duplicate (error 2627).
    [Fact]
    public async Task AddItem_SameQuoteSavedByAnotherRequest_Returns409()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var save = new SaveProbe();
        await using var app = WithProbe(factory, save);
        var client = app.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(client);

        // The first request stops just before saving; the second adds the same quote meanwhile.
        save.HoldNextSave();
        var first = AddItemAsync(client, collectionId, quoteId);
        try
        {
            await save.Held;
            (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            save.Release();
        }

        await ShouldBeConflictAsync(
            await first, "The collection changed while processing the request. Please try again.");

        // It was the primary key that refused it, not the collection's version check.
        save.Failure.Should().BeOfType<DbUpdateException>()
            .Which.InnerException.Should().BeOfType<SqlException>()
            .Which.Number.Should().Be(2627);

        // The refused request left nothing behind.
        var stored = await ReadCollectionAsync(app.Services, collectionId);
        stored.Items.Should().ContainSingle();
        stored.Version.Should().Be(1);
    }

    // Any other database error must stay a server error.
    [Fact]
    public async Task AddItem_OtherDatabaseError_Returns500()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var save = new SaveProbe();
        await using var app = WithProbe(factory, save);
        var client = app.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(client);

        // A rule added to this test's own database only, which every new item breaks (error 547).
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE CollectionItems ADD CONSTRAINT CK_CollectionItems_Test CHECK (QuoteId < 0)");
        }

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        save.Failure.Should().BeOfType<DbUpdateException>()
            .Which.InnerException.Should().BeOfType<SqlException>()
            .Which.Number.Should().Be(547);
        (await ReadCollectionAsync(app.Services, collectionId)).Items.Should().BeEmpty();
    }

    private static WebApplicationFactory<Program> WithProbe(QuotesApiFactory factory, SaveProbe probe) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ICollectionRepository>(provider => new ProbedRepository(
                ActivatorUtilities.CreateInstance<CollectionRepository>(provider), probe))));

    // Signs in as user "1", then creates a quote and an empty collection.
    private static async Task<(int CollectionId, int QuoteId)> CreateCollectionAndQuoteAsync(HttpClient client)
    {
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        return (body.GetProperty("id").GetInt32(), quoteId);
    }

    private static Task<HttpResponseMessage> AddItemAsync(HttpClient client, int collectionId, int quoteId) =>
        client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

    private static async Task ShouldBeConflictAsync(HttpResponseMessage response, string title)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("title").GetString().Should().Be(title);
    }

    private static async Task<Collection> ReadCollectionAsync(IServiceProvider services, int id)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        return await db.Collections.Include(c => c.Items).AsNoTracking().SingleAsync(c => c.Id == id);
    }

    // Lets a test hold one save, and see the database error a save failed with.
    private sealed class SaveProbe
    {
        private readonly TaskCompletionSource _held =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _holdNext;

        public Exception? Failure { get; private set; }

        public Task Held => _held.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void HoldNextSave() => Interlocked.Exchange(ref _holdNext, 1);

        public void Release() => _released.TrySetResult();

        public async Task RunAsync(Func<Task> save)
        {
            if (Interlocked.Exchange(ref _holdNext, 0) == 1)
            {
                _held.TrySetResult();
                await _released.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }

            try
            {
                await save();
            }
            catch (Exception exception)
            {
                Failure = exception;
                throw;
            }
        }
    }

    // The real repository, with every update passing through the probe.
    private sealed class ProbedRepository(ICollectionRepository inner, SaveProbe probe)
        : ICollectionRepository
    {
        public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            inner.GetByIdAsync(id, cancellationToken);

        public Task<Collection> AddAsync(Collection collection, CancellationToken cancellationToken) =>
            inner.AddAsync(collection, cancellationToken);

        public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
            probe.RunAsync(() => inner.UpdateAsync(collection, cancellationToken));

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            inner.DeleteAsync(id, cancellationToken);
    }
}
