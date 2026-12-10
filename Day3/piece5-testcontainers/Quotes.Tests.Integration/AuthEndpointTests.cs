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
}
