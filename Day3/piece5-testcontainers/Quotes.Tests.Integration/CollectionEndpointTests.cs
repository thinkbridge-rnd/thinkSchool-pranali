using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// The collection endpoints have no authorization and take ownerId from the request body.
// That is an existing issue in the API (see EXERCISE.md). These tests call them the way the
// API works today and do not change that behavior.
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
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetInt32().Should().BePositive();
        body.GetProperty("name").GetString().Should().Be("Favourites");
        body.GetProperty("ownerId").GetInt32().Should().Be(1);
        body.GetProperty("items").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task CreateCollection_MissingOwner_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });

        // Assert
        await response.ShouldBeValidationProblemForAsync("ownerId");
    }

    [Fact]
    public async Task AddItem_ExistingQuote_Returns200WithItemAddedAtFakeClockTime()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var item = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("quoteId").GetInt32().Should().Be(quoteId);
        item.GetProperty("addedAt").GetDateTimeOffset().Should().Be(factory.Clock.UtcNow);
    }

    [Fact]
    public async Task AddItem_MissingQuote_Returns404ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId = 999 });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var contentType = response.Content.Headers.ContentType;
        contentType.Should().NotBeNull("a ProblemDetails response has a body");
        contentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task RemoveItem_ItemInCollection_Returns204AndItemIsGone()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        var collectionId = await CreateCollectionAsync(client);
        var add = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });
        add.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // There is no GET for a collection, so adding the same quote again proves it was removed:
        // a duplicate would be refused with 409.
        var addAgain = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });
        addAgain.StatusCode.Should().Be(HttpStatusCode.OK);
        // Removing only takes the quote out of the collection; the quote itself still exists.
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites", ownerId = 1 });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }
}
