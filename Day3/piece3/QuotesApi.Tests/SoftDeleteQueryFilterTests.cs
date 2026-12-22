using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using Xunit;

namespace QuotesApi.Tests;

// Checks that the global query filter in QuotesDbContext hides soft-deleted quotes.
public class SoftDeleteQueryFilterTests
{
    [Fact]
    public async Task SoftDeletedQuoteIsHiddenFromGetByIdListAndCount()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(connection)
            .Options;

        int keptId, deletedId;
        await using (var setup = new QuotesDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            var kept = Quote.Create("Author One", "Kept quote").Quote!;
            var deleted = Quote.Create("Author Two", "Deleted quote").Quote!;
            setup.Quotes.AddRange(kept, deleted);
            await setup.SaveChangesAsync();
            keptId = kept.Id;
            deletedId = deleted.Id;

            // Soft-delete through the normal repository flow.
            var setupRepository = new QuoteRepository(setup, NullLogger<QuoteRepository>.Instance);
            Assert.True(await setupRepository.DeleteAsync(deletedId, CancellationToken.None));
        }

        // A new context has nothing tracked, so every result below comes from a SQL query.
        await using var db = new QuotesDbContext(options);
        var repository = new QuoteRepository(db, NullLogger<QuoteRepository>.Instance);

        var found = await repository.GetByIdAsync(deletedId, CancellationToken.None);
        var page = await repository.GetQuotesAsync(1, 10, CancellationToken.None);
        var totalCount = await repository.CountAsync(CancellationToken.None);

        Assert.Null(found);
        var visible = Assert.Single(page);
        Assert.Equal(keptId, visible.Id);
        Assert.Equal(1, totalCount);

        // Plain SQL, outside EF Core: the deleted row is still in the table with
        // IsDeleted = 1, so it is the query filter that hides it, not a hard delete.
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Quotes WHERE Id = $id AND IsDeleted = 1";
        command.Parameters.AddWithValue("$id", deletedId);
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
    }
}
