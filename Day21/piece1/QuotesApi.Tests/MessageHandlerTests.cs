using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using QuotesApi.Telemetry;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// The idempotent handlers, on a temporary SQLite file built by the real migrations. Each handler
// call gets its own DbContext, as each delivered message will get its own scope.
public sealed class MessageHandlerTests : IAsyncLifetime
{
    private static readonly Guid EventId = Guid.Parse("6f1c2a4e-8b0d-4c7a-9a1e-2f5d3b9c7e10");
    private static readonly string MessageId = EventId.ToString();

    private static readonly DateTimeOffset Now = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-handlers-{Guid.NewGuid():N}.db");

    private readonly QuotesApiTelemetry _telemetry = new();

    private QuoteCreatedEvent _event = null!;

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();

        var quote = new Quote { Author = "Ada", Text = "Hello there", CreatedByUserId = "7" };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();
        _event = new QuoteCreatedEvent(EventId, quote.Id, "7", Now.AddMinutes(-1));
    }

    public Task DisposeAsync()
    {
        _telemetry.Dispose();
        File.Delete(_databasePath);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_message_can_be_recorded_once_for_each_subscription()
    {
        await RecordAsync(NotificationHandler.SubscriptionName);
        await RecordAsync(AuditHandler.SubscriptionName);

        Assert.Equal(["audit", "notifications"], await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task The_database_rejects_the_same_message_twice_for_one_subscription()
    {
        await RecordAsync(AuditHandler.SubscriptionName);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => RecordAsync(AuditHandler.SubscriptionName));

        var sqlite = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(19, sqlite.SqliteErrorCode); // SQLITE_CONSTRAINT
        Assert.Single(await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task Audit_stores_one_entry_and_one_processed_record()
    {
        await AuditAsync();

        await using var db = CreateDb();
        var entry = Assert.Single(await db.AuditEntries.ToListAsync());
        Assert.Equal(_event.QuoteId, entry.QuoteId);
        Assert.Equal("7", entry.CreatedByUserId);
        Assert.Equal(MessageId, entry.MessageId);
        Assert.Equal(_event.OccurredAt, entry.OccurredAt);
        Assert.Equal(Now, entry.RecordedAt);
        var processed = Assert.Single(await db.ProcessedMessages.ToListAsync());
        Assert.Equal("audit", processed.SubscriptionName);
        Assert.Equal(MessageId, processed.MessageId);
        Assert.Equal(Now, processed.ProcessedAt);
    }

    [Fact]
    public async Task Audit_skips_a_message_it_has_already_processed()
    {
        await AuditAsync();
        await AuditAsync();

        Assert.Equal(1, await CountAuditEntriesAsync());
        Assert.Single(await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task Each_subscription_processes_the_same_message_for_itself()
    {
        var sender = new FakeSender();

        await NotifyAsync(sender);
        await AuditAsync();

        Assert.Equal([_event.QuoteId], sender.Sent);
        Assert.Equal(1, await CountAuditEntriesAsync());
        Assert.Equal(["audit", "notifications"], await ProcessedSubscriptionsAsync());
    }

    // A trigger makes one of the two inserts fail. The other one must be rolled back with it.
    [Theory]
    [InlineData("CREATE TRIGGER fail BEFORE INSERT ON ProcessedMessages BEGIN SELECT RAISE(ABORT, 'boom'); END")]
    [InlineData("CREATE TRIGGER fail BEFORE INSERT ON AuditEntries BEGIN SELECT RAISE(ABORT, 'boom'); END")]
    public async Task Audit_commits_neither_row_when_saving_one_of_them_fails(string createTrigger)
    {
        await ExecuteAsync(createTrigger);

        // Not a duplicate, so the error must reach the caller.
        await Assert.ThrowsAsync<DbUpdateException>(AuditAsync);

        Assert.Equal(0, await CountAuditEntriesAsync());
        Assert.Empty(await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task Audit_adds_nothing_when_another_consumer_records_the_message_first()
    {
        // Records the message after the handler has checked for it and before it saves.
        var race = new BeforeFirstSave(() => RecordAsync(AuditHandler.SubscriptionName));

        await using (var db = CreateDb(race))
        {
            await Audit(db).HandleAsync(MessageId, _event, CancellationToken.None);
        }

        Assert.True(race.Ran);
        Assert.Equal(0, await CountAuditEntriesAsync());
        Assert.Single(await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task Notification_sends_once_and_records_the_message()
    {
        var sender = new FakeSender();

        await NotifyAsync(sender);

        Assert.Equal([_event.QuoteId], sender.Sent);
        Assert.Equal(["notifications"], await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task Notification_does_not_send_a_duplicate()
    {
        var sender = new FakeSender();

        await NotifyAsync(sender);
        await NotifyAsync(sender);

        Assert.Equal([_event.QuoteId], sender.Started);
    }

    [Fact]
    public async Task Notification_is_not_recorded_when_sending_fails_so_a_retry_sends_it()
    {
        var attempts = 0;
        var sender = new FakeSender((_, _) => ++attempts == 1
            ? throw new InvalidOperationException("Sending failed.")
            : Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => NotifyAsync(sender));
        Assert.Empty(await ProcessedSubscriptionsAsync());

        await NotifyAsync(sender);

        Assert.Equal([_event.QuoteId], sender.Sent);
        Assert.Equal(["notifications"], await ProcessedSubscriptionsAsync());
    }

    // The documented limit: delivery is at-least-once.
    [Fact]
    public async Task Notification_is_sent_again_when_recording_fails_after_sending()
    {
        var sender = new FakeSender();
        await ExecuteAsync(
            "CREATE TRIGGER fail BEFORE INSERT ON ProcessedMessages BEGIN SELECT RAISE(ABORT, 'boom'); END");
        await Assert.ThrowsAsync<DbUpdateException>(() => NotifyAsync(sender));

        await ExecuteAsync("DROP TRIGGER fail");
        await NotifyAsync(sender);

        Assert.Equal([_event.QuoteId, _event.QuoteId], sender.Sent);
    }

    [Fact]
    public async Task Notification_for_a_deleted_quote_sends_nothing_and_records_the_message()
    {
        var sender = new FakeSender();
        await ExecuteAsync("DELETE FROM Quotes");

        await NotifyAsync(sender);

        Assert.Empty(sender.Started);
        Assert.Equal(["notifications"], await ProcessedSubscriptionsAsync());
    }

    [Fact]
    public async Task The_app_can_build_both_handlers()
    {
        await using var factory = new QuotesApiFactory();
        using var scope = factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<NotificationHandler>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AuditHandler>());
    }

    private QuotesDbContext CreateDb(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<QuotesDbContext>()
            // Without pooling the file is released, and can be deleted, after each context.
            .UseSqlite($"Data Source={_databasePath};Pooling=False")
            .AddInterceptors(interceptors)
            .Options);

    private static AuditHandler Audit(QuotesDbContext db) =>
        new(db, new FixedClock(), NullLogger<AuditHandler>.Instance);

    private async Task AuditAsync()
    {
        await using var db = CreateDb();
        await Audit(db).HandleAsync(MessageId, _event, CancellationToken.None);
    }

    private async Task NotifyAsync(FakeSender sender)
    {
        await using var db = CreateDb();
        var handler = new NotificationHandler(
            db,
            new QuoteRepository(db, new FixedClock(), NullLogger<QuoteRepository>.Instance, _telemetry),
            sender,
            new FixedClock(),
            NullLogger<NotificationHandler>.Instance);
        await handler.HandleAsync(MessageId, _event, CancellationToken.None);
    }

    private async Task RecordAsync(string subscriptionName)
    {
        await using var db = CreateDb();
        db.ProcessedMessages.Add(new ProcessedMessage
        {
            SubscriptionName = subscriptionName,
            MessageId = MessageId,
            ProcessedAt = Now
        });
        await db.SaveChangesAsync();
    }

    private async Task<string[]> ProcessedSubscriptionsAsync()
    {
        await using var db = CreateDb();
        return await db.ProcessedMessages
            .Select(p => p.SubscriptionName)
            .OrderBy(name => name)
            .ToArrayAsync();
    }

    private async Task<int> CountAuditEntriesAsync()
    {
        await using var db = CreateDb();
        return await db.AuditEntries.CountAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = CreateDb();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class BeforeFirstSave(Func<Task> action) : SaveChangesInterceptor
    {
        public bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Ran)
            {
                Ran = true;
                await action();
            }

            return result;
        }
    }
}
