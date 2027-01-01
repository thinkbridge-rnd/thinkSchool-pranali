using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests.Api;

// Adapted from Day 12 Piece 2 QuotesEndpointTests. Its PostQuote_ValidRequest_Returns201AndSetsOwner
// is covered by PostQuote_ValidRequest_Returns201WithLocationAndBody in the characterization tests.
public sealed class QuotesEndpointTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    [Fact]
    public async Task GetQuotes_ValidPage_Returns200()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/quotes?page=1&size=10");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetQuotes_PageZero_Returns400ProblemDetails()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/quotes?page=0&size=10");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetQuoteById_MissingQuote_Returns404()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/quotes/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.read");

        using var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PostQuote_AuthorTooShort_Returns400ProblemDetails()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.write");

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "a", text = "Hello there" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task DeleteQuote_NotOwner_Returns403()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        var quoteId = await CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("2", "quotes.write");

        using var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_Owner_Returns204()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        var quoteId = await CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.write");

        using var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // Creates a quote as the given user and returns its ID.
    private static async Task<int> CreateQuoteAsync(HttpClient client, string ownerId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(ValidQuote),
            Headers = { Authorization = TestTokens.Bearer(ownerId, "quotes.write") }
        };

        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }
}
