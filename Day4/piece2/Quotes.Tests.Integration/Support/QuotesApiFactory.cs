using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

    // The fake clock the API uses for time. Tests move it forward or back.
    public FakeClock Clock { get; } =
        new(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:Provider", "SqlServer");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Jwt:Key", Key);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Seed:Email", SeedEmail);
        builder.UseSetting("Seed:Password", SeedPassword);

        // Test values for Entra ID, so tests never depend on the real tenant in appsettings.json.
        builder.UseSetting("EntraId:TenantId", TestEntraTokens.TenantId);
        builder.UseSetting("EntraId:ClientId", TestEntraTokens.ClientId);
        builder.UseSetting("EntraId:Audience", TestEntraTokens.Audience);

        builder.ConfigureServices(services =>
        {
            // Swaps the real clock for the fake one.
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // Gives the Entra scheme its issuer and signing key directly, so it never downloads
            // Microsoft's metadata. The app's own Entra settings (audiences, RS256, lifetime) still apply.
            services.Configure<JwtBearerOptions>(AuthSchemes.Entra, options =>
            {
                options.Configuration = TestEntraTokens.OpenIdConfiguration;
                // Fails loudly if anything still tries to reach the network.
                options.BackchannelHttpHandler = new NoNetworkHandler();
            });
        });
    }
}
