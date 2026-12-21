using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using Xunit;

namespace QuotesApi.Tests;

// Uses the real CollectionRepository and checks the token at EF Core's database-command layer.
public class EfCoreCancellationTests
{
    [Fact]
    public async Task AddAsyncPassesTokenToEfCommandAndSavesNothingWhenCancelled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await CreateSchemaAsync(connection);
        using var cancellation = new CancellationTokenSource();
        var interceptor = new CancelBeforeCommandInterceptor(cancellation);
        await using var db = CreateContext(connection, interceptor);
        var repository = new CollectionRepository(db, NullLogger<CollectionRepository>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.AddAsync(new Collection("Favorites", 1), cancellation.Token));

        Assert.Equal(cancellation.Token, interceptor.ReceivedToken);
        Assert.False(interceptor.CommandExecuted);
        await using var check = CreateContext(connection);
        Assert.Equal(0, await check.Collections.CountAsync());
    }

    [Fact]
    public async Task GetByIdAsyncPassesTokenToEfCommandAndDoesNotRunQueryWhenCancelled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await CreateSchemaAsync(connection);
        int collectionId;
        await using (var setup = CreateContext(connection))
        {
            var saved = new Collection("Favorites", 1);
            setup.Collections.Add(saved);
            await setup.SaveChangesAsync();
            collectionId = saved.Id;
        }

        using var cancellation = new CancellationTokenSource();
        var interceptor = new CancelBeforeCommandInterceptor(cancellation);
        await using var db = CreateContext(connection, interceptor);
        var repository = new CollectionRepository(db, NullLogger<CollectionRepository>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.GetByIdAsync(collectionId, cancellation.Token));

        Assert.Equal(cancellation.Token, interceptor.ReceivedToken);
        Assert.False(interceptor.CommandExecuted);
    }

    private static async Task CreateSchemaAsync(SqliteConnection connection)
    {
        await using var setup = CreateContext(connection);
        await setup.Database.EnsureCreatedAsync();
    }

    private static QuotesDbContext CreateContext(
        SqliteConnection connection, DbCommandInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<QuotesDbContext>().UseSqlite(connection);
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        return new QuotesDbContext(builder.Options);
    }

    // Records the token EF Core passes to the database command, then cancels it
    // before the command runs. "Executed" is only set if SQLite actually ran it.
    private sealed class CancelBeforeCommandInterceptor(CancellationTokenSource cancellation)
        : DbCommandInterceptor
    {
        public CancellationToken? ReceivedToken { get; private set; }
        public bool CommandExecuted { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            CancelBeforeRunning(cancellationToken);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            CancelBeforeRunning(cancellationToken);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            CommandExecuted = true;
            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            CommandExecuted = true;
            return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
        }

        private void CancelBeforeRunning(CancellationToken cancellationToken)
        {
            ReceivedToken = cancellationToken;
            cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
