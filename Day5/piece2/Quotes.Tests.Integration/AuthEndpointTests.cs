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

    // Each row breaks one rule of the login request: the field named is the one that must be reported.
    public static TheoryData<string, string, string> InvalidLogins => new()
    {
        { "", "any-password", "email" },
        { "   ", "any-password", "email" },
        { new string('a', 243) + "@example.com", "any-password", "email" },  // 255 characters, limit is 254
        { QuotesApiFactory.SeedEmail, "", "password" },
        { QuotesApiFactory.SeedEmail, new string('p', 129), "password" }     // limit is 128
    };

    [Theory]
    [MemberData(nameof(InvalidLogins))]
    public async Task Login_InvalidInput_Returns400ValidationProblem(
        string email, string password, string invalidField)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errors").TryGetProperty(invalidField, out _).Should().BeTrue();
    }

    [Fact]
    public async Task Login_UnknownEmail_Returns401SameAsWrongPassword()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var unknownEmail = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "nobody@example.com", password = QuotesApiFactory.SeedPassword });
        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login",
            new { email = QuotesApiFactory.SeedEmail, password = "wrong-password" });

        // Assert: an attacker must not be able to tell which emails have accounts.
        unknownEmail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var unknownBody = await unknownEmail.Content.ReadFromJsonAsync<JsonElement>();
        var wrongBody = await wrongPassword.Content.ReadFromJsonAsync<JsonElement>();
        unknownBody.GetProperty("title").GetString().Should().Be(wrongBody.GetProperty("title").GetString());
        unknownBody.GetProperty("status").GetInt32().Should().Be(wrongBody.GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task RefreshOrLogout_EmptyToken_Returns400ValidationProblem(string url)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(url, new { refresh_token = "" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("errors").TryGetProperty("refresh_token", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act: a token the server never issued.
        var response = await client.PostAsJsonAsync("/api/auth/refresh",
            new { refresh_token = "never-issued-token" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_UnknownToken_Returns204()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/logout",
            new { refresh_token = "never-issued-token" });

        // Assert: logout does not reveal whether a token exists.
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Logout_SameTokenTwice_Returns204BothTimes()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);

        // Act: a client that retries logout, for example after a network error.
        var first = await client.PostAsJsonAsync("/api/auth/logout",
            new { refresh_token = login.RefreshToken });
        var second = await client.PostAsJsonAsync("/api/auth/logout",
            new { refresh_token = login.RefreshToken });

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.NoContent);
        second.StatusCode.Should().Be(HttpStatusCode.NoContent);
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
