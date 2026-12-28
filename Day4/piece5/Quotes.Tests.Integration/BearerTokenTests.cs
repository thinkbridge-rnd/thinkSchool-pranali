using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// What protected endpoints do with bearer tokens that are broken or incomplete.
[Collection(SqlServerCollection.Name)]
public class BearerTokenTests
{
    private readonly SqlServerFixture _sql;

    public BearerTokenTests(SqlServerFixture sql) => _sql = sql;

    [Theory]
    [InlineData("abc")]    // not a JWT at all
    [InlineData("a.b.c")]  // three parts like a JWT, but the parts are not valid token content
    public async Task PostQuote_MalformedBearerToken_Returns401(string token)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes",
            new { author = "Bob", text = "Hello there" });

        // Assert: a broken token is rejected as unauthenticated, not as a server error.
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PostQuote_TokenWithoutUserId_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithoutUserId("quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes",
            new { author = "Bob", text = "Hello there" });

        // Assert: the owner comes from the token, so a token without a user cannot create a quote.
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeleteQuote_TokenWithoutUserId_Returns403AndKeepsQuote()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await TestApi.CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithoutUserId("quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert: without a user id nobody can prove ownership, so the delete is refused.
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var stillThere = await client.GetAsync($"/api/quotes/{quoteId}");
        stillThere.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CreateCollection_TokenWithoutUserId_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithoutUserId("quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });

        // Assert: the owner comes from the token, so a collection can never be created without one.
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
