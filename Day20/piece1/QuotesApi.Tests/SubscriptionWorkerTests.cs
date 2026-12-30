using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuotesApi.BackgroundJobs;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using QuotesApi.Telemetry;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// The workers with the real handlers and database, and a fake Service Bus. A message goes through
// the processor's own callback, and the fake receiver records how it was settled.
public sealed class SubscriptionWorkerTests : IAsyncDisposable
{
    private const string Notifications = "notifications";
    private const string Audit = "audit";
    private const string EventId = "6f1c2a4e-8b0d-4c7a-9a1e-2f5d3b9c7e10";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-workers-{Guid.NewGuid():N}.db");

    private readonly FakeClient _client = new();
    private readonly FakeReceiver _receiver = new();
    private readonly List<SubscriptionWorker> _workers = [];
    private ServiceProvider? _services;

    [Theory]
    [InlineData(Notifications)]
    [InlineData(Audit)]
    public async Task A_valid_message_is_handled_and_then_completed(string subscription)
    {
        var sender = new FakeSender();
        var (_, processor) = await StartWorkerAsync(subscription, sender);

        await DeliverAsync(processor, await ValidBodyAsync());

        Assert.Equal(["complete"], _receiver.Settlements);
        Assert.Equal([subscription], await ProcessedSubscriptionsAsync());
        Assert.Equal(subscription == Notifications ? 1 : 0, sender.Sent.Length);
        Assert.Equal(subscription == Audit ? 1 : 0, await CountAuditEntriesAsync());
    }

    [Theory]
    [InlineData(Notifications)]
    [InlineData(Audit)]
    public async Task A_duplicate_is_completed_without_repeating_the_work(string subscription)
    {
        var sender = new FakeSender();
        var (_, processor) = await StartWorkerAsync(subscription, sender);
        var body = await ValidBodyAsync();

        await DeliverAsync(processor, body);
        await DeliverAsync(processor, body);

        Assert.Equal(["complete", "complete"], _receiver.Settlements);
        Assert.Equal(subscription == Notifications ? 1 : 0, sender.Started.Length);
        Assert.Equal(subscription == Audit ? 1 : 0, await CountAuditEntriesAsync());
    }

    [Fact]
    public async Task A_message_whose_handler_fails_is_abandoned_and_not_completed()
    {
        var sender = new FakeSender((_, _) => throw new InvalidOperationException("Sending failed."));
        var (_, processor) = await StartWorkerAsync(Notifications, sender);

        await DeliverAsync(processor, await ValidBodyAsync());

        Assert.Equal(["abandon"], _receiver.Settlements);
        Assert.Empty(await ProcessedSubscriptionsAsync());
    }

    [Theory]
    [InlineData(Notifications, "not-json")]
    [InlineData(Notifications, "{}")]
    [InlineData(Notifications, "null")]
    [InlineData(Audit, "not-json")]
    [InlineData(Audit, "{}")]
    [InlineData(Audit, "null")]
    public async Task An_invalid_message_is_abandoned_and_never_reaches_a_handler(
        string subscription, string body)
    {
        var sender = new FakeSender();
        var (_, processor) = await StartWorkerAsync(subscription, sender);

        await DeliverAsync(processor, body);

        Assert.Equal(["abandon"], _receiver.Settlements);
        Assert.Empty(sender.Started);
        Assert.Equal(0, await CountAuditEntriesAsync());
        Assert.Empty(await ProcessedSubscriptionsAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"quoteId":0,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"quoteId":-1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"quoteId":1,"occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"quoteId":1,"createdByUserId":"  ","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"quoteId":1,"createdByUserId":"7"}""")]
    [InlineData("""{"quoteId":1,"createdByUserId":"7","occurredAt":"yesterday"}""")]
    [InlineData("""{"quoteId":1,"createdByUserId":"7","occurredAt":"0001-01-01T00:00:00+00:00"}""")]
    // Valid apart from the eventId.
    [InlineData("""{"quoteId":1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"eventId":"not-a-guid","quoteId":1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("""{"eventId":"00000000-0000-0000-0000-000000000000","quoteId":1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    public void The_reader_rejects_an_invalid_body(string body)
    {
        Assert.Throws<InvalidQuoteCreatedEventException>(
            () => QuoteCreatedEventReader.Read(EventId, BinaryData.FromString(body)));
    }

    [Fact]
    public void The_reader_rejects_a_message_without_a_MessageId()
    {
        var body = BinaryData.FromString(
            """{"eventId":"6f1c2a4e-8b0d-4c7a-9a1e-2f5d3b9c7e10","quoteId":1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""");

        Assert.Throws<InvalidQuoteCreatedEventException>(() => QuoteCreatedEventReader.Read("", body));
    }

    [Fact]
    public void The_reader_reads_what_the_publisher_writes()
    {
        var sent = new QuoteCreatedEvent(
            Guid.Parse(EventId), 101, "7", new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero));

        var read = QuoteCreatedEventReader.Read(
            EventId,
            BinaryData.FromObjectAsJson(sent, System.Text.Json.JsonSerializerOptions.Web));

        Assert.Equal(sent, read);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failure_to_settle_does_not_escape_the_worker(bool handlerSucceeds)
    {
        var (_, processor) = await StartWorkerAsync(Audit, new FakeSender());
        _receiver.FailSettlement = true;

        await DeliverAsync(processor, handlerSucceeds ? await ValidBodyAsync() : "not-json");

        // Exactly one attempt: a failed complete is not followed by an abandon.
        Assert.Equal([handlerSucceeds ? "complete" : "abandon"], _receiver.Settlements);
    }

    [Theory]
    [InlineData(Notifications)]
    [InlineData(Audit)]
    public async Task The_processor_is_started_stopped_and_disposed(string subscription)
    {
        var (worker, processor) = await StartWorkerAsync(subscription, new FakeSender());

        Assert.Equal("quote-events-day20", _client.TopicName);
        Assert.Equal(subscription, _client.SubscriptionName);
        Assert.False(_client.Options!.AutoCompleteMessages);
        Assert.Equal(1, _client.Options.MaxConcurrentCalls);
        Assert.Equal(ServiceBusReceiveMode.PeekLock, _client.Options.ReceiveMode);
        Assert.False(processor.Stopped);

        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);

        Assert.True(processor.Stopped);
        Assert.True(processor.Closed);
    }

    [Fact]
    public async Task A_message_being_handled_is_not_cancelled_when_shutdown_starts()
    {
        var release = Wait.Signal();
        var sender = new FakeSender((_, token) => release.Task.WaitAsync(token));
        var (worker, processor) = await StartWorkerAsync(Notifications, sender);
        var delivery = DeliverAsync(processor, await ValidBodyAsync());
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);

        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
        release.SetResult();
        await delivery.WaitAsync(Wait.Limit);

        Assert.Equal(["complete"], _receiver.Settlements);
    }

    [Fact]
    public async Task A_message_still_being_handled_at_the_shutdown_time_limit_is_abandoned()
    {
        var sender = new FakeSender((_, token) => Task.Delay(Timeout.Infinite, token));
        var (worker, processor) = await StartWorkerAsync(Notifications, sender);
        var delivery = DeliverAsync(processor, await ValidBodyAsync());
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);

        await worker.StopAsync(new CancellationToken(canceled: true)).WaitAsync(Wait.Limit);
        await delivery.WaitAsync(Wait.Limit);

        Assert.Equal(["abandon"], _receiver.Settlements);
        Assert.Empty(await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public void The_app_registers_both_workers()
    {
        var services = new ServiceCollection().AddInfrastructure(new ConfigurationBuilder().Build());

        var hosted = services
            .Where(service => service.ServiceType == typeof(IHostedService))
            .Select(service => service.ImplementationType);

        Assert.Contains(typeof(NotificationSubscriptionWorker), hosted);
        Assert.Contains(typeof(AuditSubscriptionWorker), hosted);
    }

    [Fact]
    public async Task The_test_host_starts_no_consumers()
    {
        await using var factory = new QuotesApiFactory();

        Assert.DoesNotContain(
            factory.Services.GetServices<IHostedService>(), service => service is SubscriptionWorker);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
        }

        if (_services is not null)
            await _services.DisposeAsync();
        File.Delete(_databasePath);
    }

    private async Task<(SubscriptionWorker, FakeProcessor)> StartWorkerAsync(
        string subscription, FakeSender sender)
    {
        _services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<QuotesDbContext>(o => o.UseSqlite($"Data Source={_databasePath};Pooling=False"))
            .AddSingleton<QuotesApiTelemetry>()
            .AddSingleton<IClock, SystemClock>()
            .AddSingleton<IQuoteNotificationSender>(sender)
            .AddScoped<IQuoteRepository, QuoteRepository>()
            .AddScoped<NotificationHandler>()
            .AddScoped<AuditHandler>()
            .BuildServiceProvider(validateScopes: true);
        await using (var scope = _services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Database.MigrateAsync();

        var options = Options.Create(new ServiceBusOptions { TopicName = "quote-events-day20" });
        var scopes = _services.GetRequiredService<IServiceScopeFactory>();
        SubscriptionWorker worker = subscription == Notifications
            ? new NotificationSubscriptionWorker(
                _client, options, scopes, NullLogger<NotificationSubscriptionWorker>.Instance)
            : new AuditSubscriptionWorker(
                _client, options, scopes, NullLogger<AuditSubscriptionWorker>.Instance);
        _workers.Add(worker);

        await worker.StartAsync(CancellationToken.None);
        await _client.Processor.Started.Task.WaitAsync(Wait.Limit);
        return (worker, _client.Processor);
    }

    // Stores a quote and returns the body of its event.
    private async Task<string> ValidBodyAsync()
    {
        await using var scope = _services!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var quote = new Quote { Author = "Ada", Text = "Hello there", CreatedByUserId = "7" };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();
        return $$"""{"eventId":"{{EventId}}","quoteId":{{quote.Id}},"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""";
    }

    private Task DeliverAsync(FakeProcessor processor, string body)
    {
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromString(body), messageId: EventId, deliveryCount: 1);
        return processor.DeliverAsync(
            new ProcessMessageEventArgs(message, _receiver, CancellationToken.None));
    }

    private async Task<string[]> ProcessedSubscriptionsAsync()
    {
        await using var scope = _services!.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .ProcessedMessages.Select(p => p.SubscriptionName).ToArrayAsync();
    }

    private async Task<int> CountAuditEntriesAsync()
    {
        await using var scope = _services!.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().AuditEntries.CountAsync();
    }

    private sealed class FakeClient : ServiceBusClient
    {
        public FakeProcessor Processor { get; } = new();

        public string? TopicName { get; private set; }

        public string? SubscriptionName { get; private set; }

        public ServiceBusProcessorOptions? Options { get; private set; }

        public override ServiceBusProcessor CreateProcessor(
            string topicName, string subscriptionName, ServiceBusProcessorOptions options)
        {
            (TopicName, SubscriptionName, Options) = (topicName, subscriptionName, options);
            return Processor;
        }
    }

    private sealed class FakeProcessor : ServiceBusProcessor
    {
        public TaskCompletionSource Started { get; } = Wait.Signal();

        public bool Stopped { get; private set; }

        public bool Closed { get; private set; }

        // Runs the handler the worker attached, as the SDK does when a message arrives.
        public Task DeliverAsync(ProcessMessageEventArgs args) => OnProcessMessageAsync(args);

        public override Task StartProcessingAsync(CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Task.CompletedTask;
        }

        public override Task StopProcessingAsync(CancellationToken cancellationToken = default)
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public override Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Closed = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeReceiver : ServiceBusReceiver
    {
        private readonly List<string> _settlements = [];

        public bool FailSettlement { get; set; }

        public string[] Settlements => [.. _settlements];

        public override Task CompleteMessageAsync(
            ServiceBusReceivedMessage message, CancellationToken cancellationToken = default) =>
            Settle("complete");

        public override Task AbandonMessageAsync(
            ServiceBusReceivedMessage message,
            IDictionary<string, object>? propertiesToModify = null,
            CancellationToken cancellationToken = default) =>
            Settle("abandon");

        private Task Settle(string how)
        {
            _settlements.Add(how);
            return FailSettlement
                ? Task.FromException(new ServiceBusException("The lock was lost.", ServiceBusFailureReason.MessageLockLost))
                : Task.CompletedTask;
        }
    }
}
