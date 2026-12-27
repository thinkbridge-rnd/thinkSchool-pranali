using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class TokenIssuerTests
{
    private readonly SqlServerFixture _sql;

    public TokenIssuerTests(SqlServerFixture sql) => _sql = sql;

    [Theory]
    [InlineData(null)]      // no "iss" claim at all
    [InlineData("null")]    // "iss": null
    [InlineData("\"\"")]    // "iss": ""
    public async Task CreateQuote_TokenWithoutUsableIssuer_Returns401(string? issuerJson)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithIssuerJson(issuerJson));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Bob", text = "Hello there" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
