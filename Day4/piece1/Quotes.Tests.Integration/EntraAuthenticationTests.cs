using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Quotes.Tests.Integration.Support;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

// Tokens here are signed with RS256 by a test tenant key. Only the EntraJwt scheme trusts that key;
// InternalJwt accepts HS256 only. So an accepted token can only have been accepted by EntraJwt.
[Collection(SqlServerCollection.Name)]
public class EntraAuthenticationTests
{
    private readonly SqlServerFixture _sql;

    public EntraAuthenticationTests(SqlServerFixture sql) => _sql = sql;

    private const string WriteScope = "access_as_user";

    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    [Theory]
    [InlineData(QuotesApiFactory.EntraIssuer, AuthSchemes.Entra)]
    [InlineData("https://sts.windows.net/" + QuotesApiFactory.EntraTenantId + "/", AuthSchemes.Entra)]
    [InlineData(QuotesApiFactory.Issuer, AuthSchemes.Internal)]
    public void SelectScheme_ChoosesSchemeByIssuer(string issuer, string expectedScheme)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization =
            "Bearer " + TestTokens.CreateEntra("entra-user-1", WriteScope, issuer: issuer);

        AuthSchemes.SelectScheme(context).Should().Be(expectedScheme);
    }

    // Entra puts the client ID in "aud" for v2 tokens; the api:// URI is also configured as valid.
    [Theory]
    [InlineData(QuotesApiFactory.EntraClientId)]
    [InlineData(QuotesApiFactory.EntraAudience)]
    public async Task CreateQuote_ValidEntraToken_Returns201(string audience)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        Authorize(client, TestTokens.CreateEntra("entra-user-1", WriteScope, audience: audience));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("createdByUserId").GetString().Should().Be("entra-user-1");
    }

    [Fact]
    public async Task CreateQuote_EntraTokenWithoutWriteScope_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        Authorize(client, TestTokens.CreateEntra("entra-user-1", "some_other_scope"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert: 403, not 401, so the token was accepted and only the permission is missing.
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DeleteQuote_EntraOwner_Returns204()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        Authorize(client, TestTokens.CreateEntra("entra-user-1", WriteScope));
        var created = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var quoteId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // Each rejected token below differs from a valid one in a single way. The reason is checked too,
    // so a test cannot pass because something else was wrong with the token.

    [Fact]
    public Task CreateQuote_EntraTokenFromAnotherTenant_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope,
                issuer: "https://login.microsoftonline.com/99999999-9999-9999-9999-999999999999/v2.0"),
            "issuer");

    [Fact]
    public Task CreateQuote_EntraTokenForAnotherApi_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope, audience: "api://some-other-api"),
            "audience");

    // Entra tokens keep the default five-minute clock skew, so this one expired well before that.
    [Fact]
    public Task CreateQuote_ExpiredEntraToken_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope, expiresInMinutes: -10),
            "expired");

    [Fact]
    public Task CreateQuote_EntraTokenSignedWithUntrustedKey_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope,
                signedWith: TestTokens.UntrustedEntraSigning()),
            "signature");

    // Our internal signing key must not be able to produce a token that passes as Entra.
    [Fact]
    public Task CreateQuote_EntraIssuerSignedWithInternalKey_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope,
                signedWith: TestTokens.InternalSigning()),
            "invalid_token");

    // And the other way round: the Entra key must not work for an internal token.
    [Fact]
    public Task CreateQuote_InternalIssuerSignedWithEntraKey_Returns401() =>
        ShouldBeRejectedAsync(
            TestTokens.CreateEntra("entra-user-1", WriteScope,
                issuer: QuotesApiFactory.Issuer, audience: QuotesApiFactory.Audience),
            "invalid_token");

    private static void Authorize(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private async Task ShouldBeRejectedAsync(string token, string reason)
    {
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        Authorize(client, token);

        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Contain("invalid_token").And.Contain(reason);
    }
}
