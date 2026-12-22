using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;
using QuotesApi.Services;
using System.Text;

namespace QuotesApi.Tests;

// Starts the real API in memory, with its own signing key and a throwaway SQLite file.
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    public const string Key = "test-signing-key-that-is-at-least-32-bytes-long!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Set directly on the host so the API's own AddDbContext sees the temp database,
        // not the default quotes.db. Without this, every test class shares one file and the
        // seed user collides when two classes start at the same time.
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_databasePath}");

        // TEST-ONLY stand-in for the Entra signature check. The real EntraJwt scheme needs Microsoft's
        // RSA keys from the tenant's metadata, which a test cannot download offline. This keeps the real
        // Entra scheme, its issuer routing, its "scp" claim mapping and the policy, but checks an HMAC key
        // instead of Microsoft's signature. Tokens made with it are NOT Microsoft-issued.
        builder.ConfigureServices(services =>
            services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
                .PostConfigure<IOptions<EntraIdSettings>>((bearer, entra) =>
                {
                    bearer.Authority = null;
                    bearer.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = entra.Value.Authority,
                        ValidateAudience = true,
                        ValidAudiences = [entra.Value.Audience, entra.Value.ClientId],
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
                        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                        ValidateLifetime = true
                    };
                }));

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={_databasePath}",
                ["Jwt:Key"] = Key,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                // The app seeds this user at startup, so the login and refresh tests have someone to log in as.
                ["Seed:Email"] = SeedEmail,
                ["Seed:Password"] = SeedPassword
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
        {
            if (File.Exists(file))
                File.Delete(file);
        }
    }
}
