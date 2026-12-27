using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using QuotesApi.Extensions;
using QuotesApi.Services;

namespace Quotes.Tests.Integration.Support;

// Starts the real API in memory, connected to the SQL Server container from SqlServerFixture.
// Each instance has its own database and its own clock.
// Create one per test, so no test sees another test's data.
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    public const string Key = "integration-test-signing-key-at-least-32-bytes!!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    // A made-up Entra tenant and app registration, so tests never depend on the real ones.
    public const string EntraTenantId = "11111111-1111-1111-1111-111111111111";
    public const string EntraClientId = "22222222-2222-2222-2222-222222222222";
    public const string EntraAudience = "api://" + EntraClientId;
    public const string EntraIssuer = "https://login.microsoftonline.com/" + EntraTenantId + "/v2.0";

    private readonly string _connectionString;

    public QuotesApiFactory(SqlServerFixture sqlServer)
    {
        // Same container for every test, but a unique database name per factory.
        // The app creates that database and applies the migrations when it starts.
        _connectionString = new SqlConnectionStringBuilder(sqlServer.ConnectionString)
        {
            InitialCatalog = $"quotes_{Guid.NewGuid():N}"
        }.ConnectionString;
    }

    // This factory's own database, for tests that need a separate connection to it.
    public string ConnectionString => _connectionString;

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

        builder.UseSetting("Database:Provider", "SqlServer");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Jwt:Key", Key);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Seed:Email", SeedEmail);
        builder.UseSetting("Seed:Password", SeedPassword);
        builder.UseSetting("EntraId:TenantId", EntraTenantId);
        builder.UseSetting("EntraId:ClientId", EntraClientId);
        builder.UseSetting("EntraId:Audience", EntraAudience);

        // Swaps the real clock for the fake one.
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // Production downloads the tenant's issuer and public keys from Microsoft. Tests supply
            // them from memory instead. Only the source changes: the app's validation rules stay.
            services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, options =>
            {
                var tenant = new OpenIdConnectConfiguration
                {
                    Issuer = EntraIssuer,
                    SigningKeys = { TestTokens.EntraPublicKey }
                };

                options.ConfigurationManager =
                    new StaticConfigurationManager<OpenIdConnectConfiguration>(tenant);
            });
        });
    }
}
