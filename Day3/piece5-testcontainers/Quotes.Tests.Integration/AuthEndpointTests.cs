using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class AuthEndpointTests
{
    private readonly SqlServerFixture _sql;

    public AuthEndpointTests(SqlServerFixture sql) => _sql = sql;

    // Also proves the fake clock and the JWT handler agree on time: the access token is issued
    // from the fake clock but validated against real time, and it must still be accepted.
    [Fact]
    public async Task Login_ValidCredentials_ReturnsTokensThatAuthenticateRequests()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await ApiTestHelpers.LoginAsSeedUserAsync(client);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = body.GetProperty("access_token").GetString();
        accessToken.Should().NotBeNullOrEmpty();
        body.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();
        body.GetProperty("expires_in").GetInt32().Should().Be(900);

        // The seed user has quotes.write by default, so the issued token must be able to create a quote.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var create = await client.PostAsJsonAsync("/api/quotes", new { author = "Bob", text = "Hello there" });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var wrongLogin = new { email = QuotesApiFactory.SeedEmail, password = "wrong-password" };

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login", wrongLogin);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ValidToken_Returns200WithRotatedTokens()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await ApiTestHelpers.LoginAsSeedUserAndReadTokensAsync(client);
        var refreshToken = login.GetProperty("refresh_token").GetString();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = refreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("access_token").GetString().Should().NotBeNullOrEmpty();
        body.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty()
            .And.NotBe(refreshToken, "refresh rotates the token");
    }

    [Fact]
    public async Task Refresh_ExpiredTokenWithFakeClock_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await ApiTestHelpers.LoginAsSeedUserAndReadTokensAsync(client);

        // Control step: before the clock moves, refresh works. Without this, a refresh
        // endpoint that always returned 401 would also pass this test.
        var beforeExpiry = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = login.GetProperty("refresh_token").GetString() });
        beforeExpiry.StatusCode.Should().Be(HttpStatusCode.OK);
        var currentRefreshToken = (await beforeExpiry.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refresh_token").GetString();

        // Move the fake clock past the 7-day refresh lifetime.
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddDays(8);

        // Act: the newest (still unused) refresh token, so the only reason to refuse it is expiry.
        var response = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = currentRefreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ValidToken_Returns204AndTokenNoLongerRefreshes()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await ApiTestHelpers.LoginAsSeedUserAndReadTokensAsync(client);
        var refreshToken = login.GetProperty("refresh_token").GetString();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/logout",
            new { refresh_token = refreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var refreshAfterLogout = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = refreshToken });
        refreshAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_MissingRefreshToken_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = "" });

        // Assert
        await response.ShouldBeValidationProblemForAsync("refresh_token");
    }
}
