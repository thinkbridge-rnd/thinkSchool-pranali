using System.Net;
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
    public async Task Refresh_ExpiredTokenWithFakeClock_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = QuotesApiFactory.SeedEmail, password = QuotesApiFactory.SeedPassword });
        var loginBody = await login.Content.ReadFromJsonAsync<JsonElement>();
        var refreshToken = loginBody.GetProperty("refresh_token").GetString();

        // Move the fake clock past the 7-day refresh lifetime.
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddDays(8);

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = refreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ValidToken_ReturnsNewTokenPair()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = login.RefreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("access_token").GetString().Should().NotBeNullOrEmpty();
        // Each refresh token works once, so the new one must be a different token.
        body.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty()
            .And.NotBe(login.RefreshToken);
    }

    [Fact]
    public async Task Refresh_ReusedToken_RevokesWholeFamily()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);
        var firstRefresh = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = login.RefreshToken });
        var firstBody = await firstRefresh.Content.ReadFromJsonAsync<JsonElement>();
        var newRefreshToken = firstBody.GetProperty("refresh_token").GetString();

        // Act: use the old token again, as a thief who copied it would.
        var reuse = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = login.RefreshToken });

        // Assert: the reused token is rejected, and so is the new one, because the whole chain is revoked.
        firstRefresh.StatusCode.Should().Be(HttpStatusCode.OK);
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var newTokenAfterReuse = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = newRefreshToken });
        newTokenAfterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ValidToken_Returns204AndRevokesToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/logout",
            new { refresh_token = login.RefreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // A logged-out refresh token can no longer be exchanged for new tokens.
        var refreshAfterLogout = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = login.RefreshToken });
        refreshAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
