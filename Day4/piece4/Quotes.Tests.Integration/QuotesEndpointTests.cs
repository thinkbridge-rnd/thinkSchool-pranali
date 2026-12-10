using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class QuotesEndpointTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    private readonly SqlServerFixture _sql;

    public QuotesEndpointTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task GetQuotes_ValidPage_Returns200()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes?page=1&size=10");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetQuotes_PageZero_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes?page=0&size=10");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task GetQuoteById_MissingQuote_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes/999");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.read"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PostQuote_ValidRequest_Returns201AndSetsOwner()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("createdByUserId").GetString().Should().Be("1");
    }

    [Fact]
    public async Task PostQuote_AuthorTooShort_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));
        var tooShort = new { author = "a", text = "Hello there" };

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", tooShort);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task DeleteQuote_NotOwner_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("2", "quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DeleteQuote_Owner_Returns204()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // Creates a quote as the given user and returns its ID.
    private static async Task<int> CreateQuoteAsync(HttpClient client, string ownerId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(ValidQuote),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(ownerId, "quotes.write")) }
        };

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }
}
