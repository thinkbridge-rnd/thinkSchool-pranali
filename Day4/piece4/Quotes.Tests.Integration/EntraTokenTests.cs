using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// Tokens that look like Microsoft Entra ID tokens, signed with a local key (see TestEntraTokens).
// No request goes to Microsoft: the factory hands the Entra scheme its key and blocks network calls.
[Collection(SqlServerCollection.Name)]
public class EntraTokenTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    private readonly SqlServerFixture _sql;

    public EntraTokenTests(SqlServerFixture sql) => _sql = sql;

    // v2 tokens carry the client ID as the audience; v1 tokens carry the api:// URI. Both are accepted.
    [Theory]
    [InlineData(TestEntraTokens.ClientId)]
    [InlineData(TestEntraTokens.Audience)]
    public async Task PostQuote_ValidEntraToken_IsReadOnly_Returns403(string audience)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestEntraTokens.Create(audience: audience));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert: 403, not 401, so the token was routed to the Entra scheme and accepted.
        // (The internal scheme would reject an RS256 token with 401.)
        // Entra users are read-only by design (Day 3 Piece 2). The write policy requires the API's
        // own "scope" claim, which only internal tokens carry. The token claims scp "quotes.write"
        // on purpose: even that must not bypass the read-only policy.
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("signed with another key")]
    [InlineData("wrong audience")]
    [InlineData("expired")]
    [InlineData("issuer of another tenant")]
    [InlineData("signed with the internal HS256 key")]
    public async Task PostQuote_InvalidEntraToken_Returns401(string problem)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", CreateInvalidToken(problem));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static string CreateInvalidToken(string problem) => problem switch
    {
        "signed with another key" => TestEntraTokens.Create(signingCredentials:
            new SigningCredentials(TestEntraTokens.OtherKey, SecurityAlgorithms.RsaSha256)),

        "wrong audience" => TestEntraTokens.Create(audience: "api://some-other-api"),

        // Ended an hour ago, well past the default 5-minute clock tolerance.
        "expired" => TestEntraTokens.Create(expires: DateTime.UtcNow.AddHours(-1)),

        // Still starts with login.microsoftonline.com, so it reaches the Entra scheme, but it is not our tenant.
        "issuer of another tenant" => TestEntraTokens.Create(
            issuer: "https://login.microsoftonline.com/99999999-9999-9999-9999-999999999999/v2.0"),

        // Someone who knows the internal key must not be able to pass as an Entra user: Entra accepts RS256 only.
        "signed with the internal HS256 key" => TestEntraTokens.Create(signingCredentials:
            new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
                SecurityAlgorithms.HmacSha256)),

        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null)
    };
}
