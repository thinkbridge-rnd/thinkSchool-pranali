using System.Net;
using System.Net.Http.Headers;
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

    // A collection's owner is stored as "{issuer}|{subject}".
    private const string User1Key = QuotesApiFactory.Issuer + "|1";

    private static readonly object ValidCollection = new { name = "Favourites" };

    // Authentication

    [Fact]
    public async Task CreateCollection_NoToken_Returns401()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetCollection_NoToken_Returns401()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync($"/api/collections/{collectionId}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AddAndRemoveItem_NoToken_Returns401()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        client.DefaultRequestHeaders.Authorization = null;

        var add = await AddItemAsync(client, collectionId, quoteId);
        var remove = await RemoveItemAsync(client, collectionId, quoteId);

        add.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        remove.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // Reading: any signed-in user

    [Fact]
    public async Task GetCollection_OwnerWithoutWriteScope_Returns200()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        SignIn(client, TestTokens.Create("1", "quotes.read"));

        var response = await client.GetAsync($"/api/collections/{collectionId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetCollection_AnotherUser_Returns200()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);
        SignIn(client, TestTokens.CreateEntra("entra-user-1", "access_as_user"));

        var body = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{collectionId}");

        body.GetProperty("ownerId").GetString().Should().Be(User1Key);
    }

    [Fact]
    public async Task GetCollection_MissingCollection_Returns404()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        var response = await client.GetAsync("/api/collections/999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // Write access

    [Fact]
    public async Task CreateCollection_TokenWithoutWriteScope_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.read"));

        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateCollection_EntraTokenWithoutWriteScope_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.CreateEntra("entra-user-1", "some_other_scope"));

        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // Being the owner is not enough to change a collection without the write scope.
    [Fact]
    public async Task AddAndRemoveItem_OwnerWithoutWriteScope_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        SignIn(client, TestTokens.Create("1", "quotes.read"));

        var add = await AddItemAsync(client, collectionId, quoteId);
        var remove = await RemoveItemAsync(client, collectionId, quoteId);

        add.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        remove.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // Creating

    [Fact]
    public async Task CreateCollection_Authenticated_Returns201WithCallerAsOwner()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);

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
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var request = new { name = "Favourites", ownerId = QuotesApiFactory.Issuer + "|2" };

        var response = await client.PostAsJsonAsync("/api/collections", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("ownerId").GetString().Should().Be(User1Key);
    }

    [Fact]
    public async Task CreateCollection_NameTooShort_Returns400ProblemDetails()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        var response = await client.PostAsJsonAsync("/api/collections", new { name = "ab" });

        await response.ShouldBeValidationProblemForAsync("name");
    }

    // Items

    [Fact]
    public async Task AddItem_ExistingQuote_Returns200WithItem()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var item = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("quoteId").GetInt32().Should().Be(quoteId);
        // The time comes from the fake clock, not the real one.
        item.GetProperty("addedAt").GetDateTimeOffset().Should().Be(factory.Clock.UtcNow);
    }

    [Fact]
    public async Task AddItem_MissingQuote_Returns404ProblemDetails()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        SignIn(client, TestTokens.Create("1", "quotes.write"));
        var collectionId = await CreateCollectionAsync(client);

        var response = await AddItemAsync(client, collectionId, quoteId: 999);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var contentType = response.Content.Headers.ContentType;
        contentType.Should().NotBeNull("a ProblemDetails response has a body");
        contentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task RemoveItem_ItemInCollection_Returns204AndItemIsGone()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await RemoveItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountItemsAsync(client, collectionId)).Should().Be(0);
        // Removing only takes the quote out of the collection; the quote itself still exists.
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));

        var response = await RemoveItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // Ownership

    [Fact]
    public async Task AddItem_NotOwner_Returns403AndAddsNothing()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        SignIn(client, TestTokens.Create("2", "quotes.write"));

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountItemsAsync(client, collectionId)).Should().Be(0);
    }

    [Fact]
    public async Task RemoveItem_NotOwner_Returns403AndKeepsItem()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        (await AddItemAsync(client, collectionId, quoteId)).StatusCode.Should().Be(HttpStatusCode.OK);
        SignIn(client, TestTokens.Create("2", "quotes.write"));

        var response = await RemoveItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountItemsAsync(client, collectionId)).Should().Be(1);
    }

    // Internal user "1" and an Entra user whose subject is also "1" are different people.
    [Fact]
    public async Task AddItem_EntraUserWithSameSubjectAsInternalOwner_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.Create("1", "quotes.write"));
        SignIn(client, TestTokens.CreateEntra("1", "access_as_user"));

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AddItem_InternalUserWithSameSubjectAsEntraOwner_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.CreateEntra("1", "access_as_user"));
        SignIn(client, TestTokens.Create("1", "quotes.write"));

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AddItem_AnotherEntraUser_Returns403()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.CreateEntra("entra-user-1", "access_as_user"));
        SignIn(client, TestTokens.CreateEntra("entra-user-2", "access_as_user"));

        var response = await AddItemAsync(client, collectionId, quoteId);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EntraUser_CanCreateAndModifyOwnCollection()
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var (collectionId, quoteId) = await CreateCollectionAndQuoteAsync(
            client, TestTokens.CreateEntra("entra-user-1", "access_as_user"));

        var add = await AddItemAsync(client, collectionId, quoteId);
        var saved = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{collectionId}");
        var remove = await RemoveItemAsync(client, collectionId, quoteId);

        saved.GetProperty("ownerId").GetString()
            .Should().Be(QuotesApiFactory.EntraIssuer + "|entra-user-1");
        add.StatusCode.Should().Be(HttpStatusCode.OK);
        remove.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // Every later request on this client is sent with this token.
    private static void SignIn(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    // Creates a quote, then signs in with the given token and creates a collection it owns.
    private static async Task<(int CollectionId, int QuoteId)> CreateCollectionAndQuoteAsync(
        HttpClient client, string ownerToken)
    {
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        SignIn(client, ownerToken);
        return (await CreateCollectionAsync(client), quoteId);
    }

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/collections", ValidCollection);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private static Task<HttpResponseMessage> AddItemAsync(HttpClient client, int collectionId, int quoteId) =>
        client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

    private static Task<HttpResponseMessage> RemoveItemAsync(HttpClient client, int collectionId, int quoteId) =>
        client.DeleteAsync($"/api/collections/{collectionId}/items/{quoteId}");

    private static async Task<int> CountItemsAsync(HttpClient client, int collectionId)
    {
        var body = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{collectionId}");
        return body.GetProperty("items").GetArrayLength();
    }
}
