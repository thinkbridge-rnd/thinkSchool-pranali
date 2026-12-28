using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Tests.Support;

// Starts the real API in memory on its own temporary SQLite file.
// Create one per test, so no test sees another test's data.
// Adapted from the Day 12 Piece 2 factory, which used SQL Server in Docker.
internal sealed class QuotesApiFactory(FakeSender? sender = null) : WebApplicationFactory<Program>
{
    public const string Key = "integration-test-signing-key-at-least-32-bytes!!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    // Replaces the real sender, so no test waits for the simulated 500 ms delay.
    private readonly FakeSender _sender = sender ?? new FakeSender();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development, so this machine's user secrets are not read.
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        // Without pooling the file is released, and can be deleted, when the host stops.
        builder.UseSetting("ConnectionStrings:DefaultConnection",
            $"Data Source={_databasePath};Pooling=False");
        builder.UseSetting("Jwt:SigningKey", Key);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Seed:Email", SeedEmail);
        builder.UseSetting("Seed:Password", SeedPassword);

        // Never reach a real trace collector, Key Vault or Application Insights from tests.
        builder.UseSetting("OpenTelemetry:Otlp:Endpoint", "");
        builder.UseSetting("KeyVault:Uri", "");
        builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", "");
        builder.UseSetting("ApplicationInsights:ConnectionString", "");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IQuoteNotificationSender>();
            services.AddSingleton<IQuoteNotificationSender>(_sender);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        File.Delete(_databasePath);
    }
}
