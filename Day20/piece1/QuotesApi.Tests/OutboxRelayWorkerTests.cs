using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Messaging;
using QuotesApi.Services;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// The background worker around the relay, and how the app registers it.
public sealed class OutboxRelayWorkerTests
{
    [Fact]
    public async Task A_quote_posted_to_the_running_app_is_published_and_marked_sent()
    {
        var published = Wait.Signal();
        var publisher = new FakePublisher((_, _) =>
        {
            published.TrySetResult();
            return Task.CompletedTask;
        });
        await using var factory = new QuotesApiFactory(publisher, runRelay: true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("7", "quotes.write");

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Ada", text = "Hello there" });
        await published.Task.WaitAsync(Wait.Limit);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await EventuallyAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            return await db.OutboxMessages.AnyAsync(m => m.SentAtUtc != null);
        });
        Assert.Single(publisher.Published);
    }

    [Fact]
    public async Task The_worker_carries_on_after_a_pass_fails()
    {
        await using var database = new OutboxDatabase();
        var published = Wait.Signal();
        var publisher = new FakePublisher((_, _) =>
        {
            published.TrySetResult();
            return Task.CompletedTask;
        });
        var log = new ErrorSignal();
        await using var services = Services(database, publisher);
        using var worker = Worker(services, log);

        // No tables yet, so the first passes fail.
        await worker.StartAsync(CancellationToken.None);
        await log.Logged.Task.WaitAsync(Wait.Limit);
        await database.MigrateAsync();
        await database.AddQuoteAsync();

        await published.Task.WaitAsync(Wait.Limit);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
    }

    [Fact]
    public void The_app_registers_the_relay_as_scoped_and_its_worker_as_a_hosted_service()
    {
        var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().Build());

        Assert.Equal(
            ServiceLifetime.Scoped,
            services.Single(s => s.ServiceType == typeof(OutboxRelay)).Lifetime);
        Assert.Contains(
            services,
            s => s.ServiceType == typeof(IHostedService) &&
                 s.ImplementationType == typeof(OutboxRelayWorker));
    }

    [Fact]
    public async Task The_test_host_runs_no_relay_unless_asked()
    {
        await using var factory = new QuotesApiFactory();

        Assert.DoesNotContain(
            factory.Services.GetServices<IHostedService>(), service => service is OutboxRelayWorker);
    }

    private static ServiceProvider Services(OutboxDatabase database, FakePublisher publisher) =>
        new ServiceCollection()
            .AddLogging()
            .AddDbContext<QuotesDbContext>(o => o.UseSqlite(database.ConnectionString))
            .AddSingleton<IClock>(database.Clock)
            .AddSingleton<IQuoteEventPublisher>(publisher)
            .AddScoped<OutboxRelay>()
            .BuildServiceProvider(validateScopes: true);

    private static OutboxRelayWorker Worker(ServiceProvider services, ILogger<OutboxRelayWorker> log) =>
        new(services.GetRequiredService<IServiceScopeFactory>(), log);

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        using var limit = new CancellationTokenSource(Wait.Limit);
        while (!await condition())
            await Task.Delay(20, limit.Token);
    }

    // Completes when the worker first logs an error.
    private sealed class ErrorSignal : ILogger<OutboxRelayWorker>
    {
        public TaskCompletionSource Logged { get; } = Wait.Signal();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
                Logged.TrySetResult();
        }
    }
}
