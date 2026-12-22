using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace QuotesApi.Tests;

// Collection mutations need quotes.write, the owner comes from the token, and only the owner may add or remove items.
public class CollectionAuthorizationTests(QuotesApiFactory factory) : IClassFixture<QuotesApiFactory>
{
    private const string CollectionName = "Favourites";

    [Fact]
    public async Task Create_collection_without_a_token_returns_401()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/collections", new { name = CollectionName });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_collection_without_the_write_scope_returns_403()
    {
        var client = ClientFor(TestTokens.Create("41", "quotes.read"));

        var response = await client.PostAsJsonAsync("/api/collections", new { name = CollectionName });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_collection_takes_the_owner_from_the_token_and_ignores_the_body()
    {
        var client = ClientFor(TestTokens.Create("41", "quotes.write"));

        var response = await client.PostAsJsonAsync(
            "/api/collections", new { name = CollectionName, ownerId = 999 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(41, body.GetProperty("ownerId").GetInt32());
    }

    [Fact]
    public async Task Add_item_without_a_token_returns_401()
    {
        var response = await factory.CreateClient()
            .PostAsJsonAsync("/api/collections/1/items", new { quoteId = 1 });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Add_item_without_the_write_scope_returns_403()
    {
        var collectionId = await CreateCollectionAsync("61");
        var quoteId = await AddQuoteAsync();
        var client = ClientFor(TestTokens.Create("61", "quotes.read"));

        var response = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Add_item_by_a_non_owner_returns_403_and_adds_nothing()
    {
        var collectionId = await CreateCollectionAsync("62");
        var quoteId = await AddQuoteAsync();
        var intruder = ClientFor(TestTokens.Create("63", "quotes.write"));

        var response = await intruder.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await CountItemsAsync(collectionId));
    }

    [Fact]
    public async Task Add_item_by_the_owner_returns_200()
    {
        var collectionId = await CreateCollectionAsync("64");
        var quoteId = await AddQuoteAsync();
        var owner = ClientFor(TestTokens.Create("64", "quotes.write"));

        var response = await owner.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountItemsAsync(collectionId));
    }

    [Fact]
    public async Task Remove_item_without_a_token_returns_401()
    {
        var response = await factory.CreateClient()
            .DeleteAsync("/api/collections/1/items/1");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Remove_item_by_a_non_owner_returns_403_and_keeps_the_item()
    {
        var collectionId = await CreateCollectionAsync("65");
        var quoteId = await AddQuoteAsync();
        await ClientFor(TestTokens.Create("65", "quotes.write"))
            .PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });
        var intruder = ClientFor(TestTokens.Create("66", "quotes.write"));

        var response = await intruder.DeleteAsync(
            $"/api/collections/{collectionId}/items/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, await CountItemsAsync(collectionId));
    }

    [Fact]
    public async Task Remove_item_by_the_owner_returns_204()
    {
        var collectionId = await CreateCollectionAsync("67");
        var quoteId = await AddQuoteAsync();
        var owner = ClientFor(TestTokens.Create("67", "quotes.write"));
        await owner.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        var response = await owner.DeleteAsync(
            $"/api/collections/{collectionId}/items/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CountItemsAsync(collectionId));
    }

    private HttpClient ClientFor(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<int> CreateCollectionAsync(string ownerId)
    {
        var response = await ClientFor(TestTokens.Create(ownerId, "quotes.write"))
            .PostAsJsonAsync("/api/collections", new { name = CollectionName });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private async Task<int> AddQuoteAsync()
    {
        var response = await ClientFor(TestTokens.Create("1", "quotes.write"))
            .PostAsJsonAsync("/api/quotes", new { author = "Bob", text = "Hello" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private async Task<int> CountItemsAsync(int collectionId)
    {
        var response = await factory.CreateClient()
            .GetAsync($"/api/collections/{collectionId}");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("items").GetArrayLength();
    }
}
