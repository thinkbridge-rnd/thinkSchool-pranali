using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Trace;
using QuotesApi.Extensions;
using QuotesApi.Services;
using Serilog.Core;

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

    // The made-up Entra app registration and issuer that test tokens use (see TestEntraTokens).
    public const string EntraClientId = TestEntraTokens.ClientId;
    public const string EntraIssuer = TestEntraTokens.Issuer;

    private readonly string _connectionString;
    private readonly string _appInsightsConnectionString;

    // appInsightsConnectionString: null keeps Application Insights off (the default for tests).
    public QuotesApiFactory(SqlServerFixture sqlServer, string? appInsightsConnectionString = null)
    {
        _appInsightsConnectionString = appInsightsConnectionString ?? "";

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
    public FakeClock Clock { get; } =
        new(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));

    // Every Serilog event this API instance writes (picked up by ReadFrom.Services in Program.cs).
    public InMemoryLogSink LogSink { get; } = new();

    // The real HttpContext.TraceIdentifier of every request this API instance handled.
    public TraceIdentifierRecorder RequestRecorder { get; } = new();

    // Every finished span this API instance's tracer exported (in-memory exporter, per factory).
    public SpanCollector Spans { get; } = new();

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

        // Tests run as Development, which points OTLP at a local collector. No collector runs
        // during tests, so turn both exporters off; tracing itself stays switched on.
        builder.UseSetting("OpenTelemetry:Otlp:Endpoint", "");
        builder.UseSetting("OpenTelemetry:ConsoleExporter", "false");

        // Never reach a real Key Vault or Application Insights from tests, even if the machine
        // has APPLICATIONINSIGHTS_CONNECTION_STRING set. Only AzureMonitorTests pass a fake one.
        builder.UseSetting("KeyVault:Uri", "");
        builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", _appInsightsConnectionString);
        builder.UseSetting("ApplicationInsights:ConnectionString", "");

        builder.ConfigureServices(services =>
        {
            // Swaps the real clock for the fake one.
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // Captures log events in memory, per factory, so no global Serilog state is shared between tests.
            services.AddSingleton<ILogEventSink>(LogSink);
            services.AddSingleton<IStartupFilter>(RequestRecorder);

            // Adds an in-memory exporter to the app's own tracer, writing into this factory's collector.
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(Spans));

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
