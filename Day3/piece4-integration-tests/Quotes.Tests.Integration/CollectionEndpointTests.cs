using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

public class CollectionEndpointTests
{
    // A collection's owner is stored as "{issuer}|{subject}".
    private const string User1Key = QuotesApiFactory.Issuer + "|1";

    private static readonly object ValidCollection = new { name = "Favourites" };

    [Fact]
    public async Task CreateCollection_NoToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateCollection_TokenWithoutWriteScope_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.read"));

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateCollection_Authenticated_Returns201WithCallerAsOwner()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetInt32();
        id.Should().BePositive();
        body.GetProperty("name").GetString().Should().Be("Favourites");
        body.GetProperty("ownerId").GetString().Should().Be(User1Key);
        body.GetProperty("items").GetArrayLength().Should().Be(0);

        // The Location header must lead to the saved collection.
        var saved = await client.GetFromJsonAsync<JsonElement>(response.Headers.Location);
        saved.GetProperty("id").GetInt32().Should().Be(id);
        saved.GetProperty("ownerId").GetString().Should().Be(User1Key);
    }

    [Fact]
    public async Task CreateCollection_OwnerIdInBody_IsIgnored()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var request = new { name = "Favourites", ownerId = QuotesApiFactory.Issuer + "|2" };

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("ownerId").GetString().Should().Be(User1Key);
    }

    [Fact]
    public async Task CreateCollection_NameTooShort_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "ab" });

        // Assert
        await response.ShouldBeValidationProblemForAsync("name");
    }

    [Fact]
    public async Task GetCollection_MissingCollection_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/collections/999");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AddItem_ExistingQuote_Returns200WithItemAddedAtFakeClockTime()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await AddItemAsync(client, collectionId, quoteId);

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
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await AddItemAsync(client, collectionId, quoteId: 999);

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
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountItemsAsync(client, collectionId)).Should().Be(0);
        // Removing only takes the quote out of the collection; the quote itself still exists.
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AddAndRemoveItem_NoToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        client.DefaultRequestHeaders.Authorization = null;

        // Act
        var add = await AddItemAsync(client, collectionId, quoteId);
        var remove = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        add.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        remove.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AddItem_NotOwner_Returns403AndAddsNothing()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        SignIn(client, TestTokens.Create("2", "quotes.write"));

        // Act
        var response = await AddItemAsync(client, collectionId, quoteId);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountItemsAsync(client, collectionId)).Should().Be(0);
    }

    [Fact]
    public async Task RemoveItem_NotOwner_Returns403AndKeepsItem()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);
        SignIn(client, TestTokens.Create("2", "quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountItemsAsync(client, collectionId)).Should().Be(1);
    }

    [Fact]
    public async Task AddItem_SameSubjectFromAnotherIssuer_Returns403()
    {
        // Arrange: internal user "1" owns the collection; an Entra user whose subject is also "1" tries.
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        SignIn(client, TestTokens.CreateEntra("1", "access_as_user"));

        // Act
        var response = await AddItemAsync(client, collectionId, quoteId);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EntraUser_CanCreateAndModifyOwnCollection()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, TestTokens.CreateEntra("entra-user-1", "access_as_user"));

        // Act
        var create = await client.PostAsJsonAsync("/api/collections", ValidCollection);
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await create.Content.ReadFromJsonAsync<JsonElement>();
        var collectionId = body.GetProperty("id").GetInt32();
        var add = await AddItemAsync(client, collectionId, quoteId);
        var remove = await client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

        // Assert
        body.GetProperty("ownerId").GetString()
            .Should().Be(QuotesApiFactory.EntraIssuer + "|entra-user-1");
        add.StatusCode.Should().Be(HttpStatusCode.OK);
        remove.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // Every later request on this client is sent with this token.
    private static void SignIn(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private static Task<HttpResponseMessage> AddItemAsync(HttpClient client, int collectionId, int quoteId) =>
        client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

    private static async Task<int> CountItemsAsync(HttpClient client, int collectionId)
    {
        var body = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{collectionId}");
        return body.GetProperty("items").GetArrayLength();
    }
}
