using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuotesApi.Messaging;

namespace QuotesApi.Tests.Support;

// Starts the real API in memory on its own temporary SQLite file.
// Create one per test, so no test sees another test's data.
// Adapted from the Day 12 Piece 2 factory, which used SQL Server in Docker.
internal sealed class QuotesApiFactory(FakePublisher? publisher = null, bool runRelay = false)
    : WebApplicationFactory<Program>
{
    public const string Key = "integration-test-signing-key-at-least-32-bytes!!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    // Replaces the Service Bus publisher, so no test needs Azure or a sign-in.
    private readonly FakePublisher _publisher = publisher ?? new FakePublisher();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not Development, so this machine's user secrets are not read.
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        // Without pooling the file is released, and can be deleted, when the host stops.
        builder.UseSetting("ConnectionStrings:DefaultConnection",
            $"Data Source={_databasePath};Pooling=False");
        // No Redis in tests: HybridCache runs with its in-memory level only.
        builder.UseSetting("ConnectionStrings:Redis", "");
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

        // A second guard, after removing the workers below: ".invalid" never resolves, so a test
        // cannot reach a real namespace even with a signed-in "az login" on this machine.
        builder.UseSetting("ServiceBus:FullyQualifiedNamespace", "tests.servicebus.invalid");

        builder.ConfigureTestServices(services =>
        {
            // No consumers in API tests: they would try to receive real messages.
            var workers = services
                .Where(service => service.ServiceType == typeof(IHostedService) &&
                                  service.ImplementationType?.IsSubclassOf(typeof(SubscriptionWorker)) == true)
                .ToList();
            foreach (var worker in workers)
                services.Remove(worker);

            // No relay either, unless the test is about it: rows would change under the test.
            if (!runRelay)
            {
                services.Remove(services.Single(
                    service => service.ImplementationType == typeof(OutboxRelayWorker)));
            }

            services.RemoveAll<IQuoteEventPublisher>();
            services.AddSingleton<IQuoteEventPublisher>(_publisher);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        File.Delete(_databasePath);
    }
}
