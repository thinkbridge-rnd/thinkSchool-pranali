using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// The relay on a real SQLite database, with a fake publisher. Each pass gets its own relay and
// DbContext, as each pass of the worker gets its own scope. A later pass therefore knows only what
// the database holds, as the app would after a restart.
public sealed class OutboxRelayTests : IAsyncLifetime
{
    private readonly OutboxDatabase _database = new();

    private DateTime Now => _database.Clock.UtcNow.UtcDateTime;

    public Task InitializeAsync() => _database.MigrateAsync();

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task A_pending_event_is_published_with_its_EventId_and_then_marked_sent()
    {
        var added = await _database.AddQuoteAsync();
        OutboxMessage? whilePublishing = null;
        var publisher = new FakePublisher(async (_, _) => whilePublishing = await _database.RowAsync());

        await RunAsync(publisher);

        var published = Assert.Single(publisher.Published);
        Assert.Equal(added.EventId, published.EventId);
        Assert.Equal(added.QuoteId, published.QuoteId);
        Assert.Equal("7", published.CreatedByUserId);
        // Not marked before the publish has succeeded.
        Assert.Null(whilePublishing!.SentAtUtc);
        Assert.Equal(Now, (await _database.RowAsync()).SentAtUtc);
    }

    [Fact]
    public async Task A_sent_event_is_not_published_again()
    {
        await _database.AddQuoteAsync();
        var publisher = new FakePublisher();

        await RunAsync(publisher);
        await RunAsync(publisher);

        Assert.Single(publisher.Published);
    }

    [Fact]
    public async Task A_failed_publish_leaves_the_event_pending()
    {
        await _database.AddQuoteAsync();

        await RunAsync(Failing());

        Assert.Null((await _database.RowAsync()).SentAtUtc);
    }

    [Fact]
    public async Task A_new_relay_publishes_a_pending_event_with_the_same_EventId()
    {
        var added = await _database.AddQuoteAsync();
        var failing = Failing();
        await RunAsync(failing);
        var publisher = new FakePublisher();

        await RunAsync(publisher);

        Assert.Equal(added.EventId, Assert.Single(failing.Published).EventId);
        Assert.Equal(added.EventId, Assert.Single(publisher.Published).EventId);
        Assert.NotNull((await _database.RowAsync()).SentAtUtc);
    }

    // The crash the outbox is for: the broker has the message, but the app never records that. A
    // trigger makes exactly that update fail. No process is killed.
    [Fact]
    public async Task An_event_published_but_not_marked_sent_is_published_again_with_the_same_EventId()
    {
        var added = await _database.AddQuoteAsync();
        await _database.ExecuteAsync(
            "CREATE TRIGGER crash BEFORE UPDATE OF SentAtUtc ON OutboxMessages " +
            "BEGIN SELECT RAISE(ABORT, 'simulated crash'); END");
        var publisher = new FakePublisher();

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => RunAsync(publisher));

        Assert.Contains("simulated crash", Assert.IsType<SqliteException>(error.InnerException).Message);
        Assert.Single(publisher.Published);
        Assert.Null((await _database.RowAsync()).SentAtUtc);

        await _database.ExecuteAsync("DROP TRIGGER crash");
        await RunAsync(publisher);

        Assert.Equal([added.EventId, added.EventId], publisher.Published.Select(e => e.EventId));
        Assert.NotNull((await _database.RowAsync()).SentAtUtc);

        // Both copies reach the real audit handler, which records the event once.
        foreach (var delivered in publisher.Published)
        {
            await using var db = _database.CreateDb();
            await new AuditHandler(db, _database.Clock, NullLogger<AuditHandler>.Instance)
                .HandleAsync(delivered.EventId.ToString(), delivered, CancellationToken.None);
        }

        await using var check = _database.CreateDb();
        Assert.Equal(1, await check.AuditEntries.CountAsync());
    }

    [Fact]
    public async Task A_publish_cancelled_by_shutdown_leaves_the_event_pending()
    {
        await _database.AddQuoteAsync();
        await _database.AddQuoteAsync();
        using var stopping = new CancellationTokenSource();
        var publisher = new FakePublisher(async (_, cancellationToken) =>
        {
            await stopping.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RunAsync(publisher, stopping.Token));

        Assert.Single(publisher.Published);
        Assert.All(await _database.RowsAsync(), row => Assert.Null(row.SentAtUtc));
    }

    [Fact]
    public async Task A_publish_that_succeeds_as_shutdown_starts_is_still_recorded()
    {
        await _database.AddQuoteAsync();
        await _database.AddQuoteAsync();
        using var stopping = new CancellationTokenSource();
        var publisher = new FakePublisher((_, _) => stopping.CancelAsync());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RunAsync(publisher, stopping.Token));

        Assert.Single(publisher.Published);
        var rows = await _database.RowsAsync();
        Assert.NotNull(rows[0].SentAtUtc);
        Assert.Null(rows[1].SentAtUtc);
    }

    [Theory]
    [InlineData("Payload", "not-json")]
    [InlineData("Payload", "{}")]
    [InlineData("Payload", """{"eventId":"11111111-1111-1111-1111-111111111111","quoteId":1,"createdByUserId":"7","occurredAt":"2030-01-02T03:04:05Z"}""")]
    [InlineData("Type", "SomethingElse")]
    public async Task An_invalid_row_is_never_published_and_stays_pending(string column, string value)
    {
        await _database.AddQuoteAsync();
        await using (var db = _database.CreateDb())
        {
            if (column == "Payload")
                await db.OutboxMessages.ExecuteUpdateAsync(s => s.SetProperty(m => m.Payload, value));
            else
                await db.OutboxMessages.ExecuteUpdateAsync(s => s.SetProperty(m => m.Type, value));
        }

        var publisher = new FakePublisher();

        await RunAsync(publisher);

        Assert.Empty(publisher.Published);
        Assert.Null((await _database.RowAsync()).SentAtUtc);
    }

    [Fact]
    public async Task Many_failing_rows_do_not_stop_a_newer_row_being_published()
    {
        var failing = new List<Guid>();
        for (var i = 0; i < 25; i++)
            failing.Add((await _database.AddQuoteAsync()).EventId);
        var newer = await _database.AddQuoteAsync();
        var publisher = new FakePublisher((e, _) => failing.Contains(e.EventId)
            ? Task.FromException(new InvalidOperationException("Rejected."))
            : Task.CompletedTask);

        await RunAsync(publisher);

        var rows = await _database.RowsAsync();
        Assert.Equal(newer.EventId, Assert.Single(rows, row => row.SentAtUtc != null).EventId);
    }

    private static FakePublisher Failing() =>
        new((_, _) => Task.FromException(new InvalidOperationException("Service Bus is unavailable.")));

    private async Task RunAsync(FakePublisher publisher, CancellationToken stoppingToken = default)
    {
        await using var db = _database.CreateDb();
        var relay = new OutboxRelay(db, publisher, _database.Clock, NullLogger<OutboxRelay>.Instance);
        await relay.RunOnceAsync(stoppingToken);
    }
}
