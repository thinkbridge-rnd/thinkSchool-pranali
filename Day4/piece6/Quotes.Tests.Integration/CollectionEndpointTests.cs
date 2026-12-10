using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class CollectionEndpointTests
{
    private readonly SqlServerFixture _sql;

    public CollectionEndpointTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task CreateCollection_ValidOwner_Returns200()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var request = new { name = "Favourites", ownerId = 1 };

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AddItem_ExistingQuote_Returns200WithItem()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await TestApi.CreateQuoteAsync(client, ownerId: "1");
        var created = await client.PostAsJsonAsync("/api/collections",
            new { name = "Favourites", ownerId = 1 });
        var collection = await created.Content.ReadFromJsonAsync<JsonElement>();
        var collectionId = collection.GetProperty("id").GetInt32();

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items");
        items.GetArrayLength().Should().Be(1);
        items[0].GetProperty("quoteId").GetInt32().Should().Be(quoteId);
        // The time comes from the fake clock, not the real one.
        items[0].GetProperty("addedAt").GetDateTimeOffset().Should().Be(factory.Clock.UtcNow);
    }

    [Fact]
    public async Task RemoveItem_ItemInCollection_Returns204AndItemIsGone()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await TestApi.CreateQuoteAsync(client, ownerId: "1");
        var created = await client.PostAsJsonAsync("/api/collections",
            new { name = "Favourites", ownerId = 1 });
        var collection = await created.Content.ReadFromJsonAsync<JsonElement>();
        var collectionId = collection.GetProperty("id").GetInt32();
        await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // There is no GET for a collection, so removing the same item again proves it is gone.
        var removedAgain = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");
        removedAgain.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
