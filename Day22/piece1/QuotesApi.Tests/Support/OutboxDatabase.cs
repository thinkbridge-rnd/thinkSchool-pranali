using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using QuotesApi.Telemetry;

namespace QuotesApi.Tests.Support;

// A temporary SQLite file built by the real migrations, with a clock the test moves by hand.
// Rows are written by the real repository, so the relay reads exactly what the app stores.
internal sealed class OutboxDatabase : IAsyncDisposable
{
    private readonly string _path =
        Path.Combine(Path.GetTempPath(), $"quotes-outbox-{Guid.NewGuid():N}.db");

    private readonly QuotesApiTelemetry _telemetry = new();

    public AdjustableClock Clock { get; } = new();

    public string ConnectionString => $"Data Source={_path};Pooling=False";

    public QuotesDbContext CreateDb(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(ConnectionString)
            .AddInterceptors(interceptors)
            .Options);

    public async Task MigrateAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public async Task<OutboxMessage> AddQuoteAsync()
    {
        await using var db = CreateDb();
        var repository = new QuoteRepository(
            db, Clock, NullLogger<QuoteRepository>.Instance, _telemetry);
        var quote = await repository.AddAsync(
            new Quote { Author = "Ada", Text = "Hello there", CreatedByUserId = "7" },
            CancellationToken.None);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.QuoteId == quote.Id);
    }

    public async Task<OutboxMessage> RowAsync()
    {
        await using var db = CreateDb();
        return await db.OutboxMessages.AsNoTracking().SingleAsync();
    }

    public async Task<List<OutboxMessage>> RowsAsync()
    {
        await using var db = CreateDb();
        return await db.OutboxMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync();
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var db = CreateDb();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    public ValueTask DisposeAsync()
    {
        _telemetry.Dispose();
        File.Delete(_path);
        return ValueTask.CompletedTask;
    }
}

internal sealed class AdjustableClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);

    public void Advance(TimeSpan by) => UtcNow += by;
}
