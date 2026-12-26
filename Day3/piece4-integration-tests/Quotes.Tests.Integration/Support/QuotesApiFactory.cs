using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;
using QuotesApi.Services;

namespace Quotes.Tests.Integration.Support;

// Starts the real API in memory. Each instance has its own database and its own clock.
// Create one per test, so no test sees another test's data.
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    public const string Key = "integration-test-signing-key-at-least-32-bytes!!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    // Made-up Entra IDs, so tests do not depend on the real tenant in appsettings.json.
    private const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    private const string EntraClientId = "22222222-2222-2222-2222-222222222222";
    public const string EntraAudience = "api://" + EntraClientId;
    public const string EntraIssuer = "https://login.microsoftonline.com/" + EntraTenantId + "/v2.0";

    // A unique name per factory, so each test gets a separate database.
    private readonly string _connectionString =
        $"Data Source=quotes-integration-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";

    // Keeps the in-memory database alive. When this connection closes, the database is deleted.
    private readonly SqliteConnection _keepAlive;

    public QuotesApiFactory()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
    }

    // The fake clock the API uses for time. Tests move it forward or back.
    // It starts at the real current time on purpose. The app reads IClock when it issues tokens and
    // when it checks refresh-token expiry, but the JWT bearer handler checks access-token expiry
    // against the real system time. Starting both clocks at the same moment keeps access tokens
    // issued by /api/auth/login valid for real requests. A fixed past date would make every
    // login-issued access token already expired.
    public FakeClock Clock { get; } = new(DateTimeOffset.UtcNow);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing", not the default "Development": Development also loads the developer's
        // user-secrets, which would make the test configuration depend on the machine.
        builder.UseEnvironment("Testing");

        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Jwt:Key", Key);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Seed:Email", SeedEmail);
        builder.UseSetting("Seed:Password", SeedPassword);
        builder.UseSetting("EntraId:TenantId", EntraTenantId);
        builder.UseSetting("EntraId:ClientId", EntraClientId);
        builder.UseSetting("EntraId:Audience", EntraAudience);

        builder.ConfigureServices(services =>
        {
            // Swaps the real clock for the fake one.
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // TEST ONLY: the Entra scheme checks the test key instead of Microsoft's signature.
            // Runs after the app's own setup, so its audience and lifetime checks stay in place.
            services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, bearer =>
            {
                // No metadata download from Microsoft, so the issuer and key are set here.
                bearer.ConfigurationManager = null;
                bearer.TokenValidationParameters.ValidIssuer = EntraIssuer;
                bearer.TokenValidationParameters.IssuerSigningKey =
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key));
                bearer.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _keepAlive.Dispose();
    }
}
