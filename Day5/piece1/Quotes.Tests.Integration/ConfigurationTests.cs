using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// Checks that JwtOptions is bound from configuration and that a later source
// (an environment variable) overrides appsettings.json.
[Collection(SqlServerCollection.Name)]
public class ConfigurationTests
{
    private const string LifetimeVariable = "Jwt__AccessTokenLifetime";

    private readonly SqlServerFixture _sql;

    public ConfigurationTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task AccessTokenLifetime_FromAppsettings_Is15Minutes()
    {
        await using var factory = new QuotesApiFactory(_sql);

        var (expiresIn, tokenLifetime) = await LoginAsync(factory);

        expiresIn.Should().Be(900);
        tokenLifetime.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task AccessTokenLifetime_EnvironmentVariable_OverridesAppsettings()
    {
        // Tests in this collection run one at a time, so the process-wide variable is safe here.
        var previous = Environment.GetEnvironmentVariable(LifetimeVariable);
        Environment.SetEnvironmentVariable(LifetimeVariable, "00:05:00");
        try
        {
            await using var factory = new QuotesApiFactory(_sql);

            var (expiresIn, tokenLifetime) = await LoginAsync(factory);

            expiresIn.Should().Be(300);
            tokenLifetime.Should().Be(TimeSpan.FromMinutes(5));
        }
        finally
        {
            Environment.SetEnvironmentVariable(LifetimeVariable, previous);
        }
    }

    // Returns expires_in from the response and the real lifetime inside the JWT (exp - iat).
    private static async Task<(int ExpiresIn, TimeSpan TokenLifetime)> LoginAsync(QuotesApiFactory factory)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = QuotesApiFactory.SeedEmail, password = QuotesApiFactory.SeedPassword });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = new JsonWebToken(body.GetProperty("access_token").GetString());
        return (body.GetProperty("expires_in").GetInt32(), token.ValidTo - token.IssuedAt);
    }
}
