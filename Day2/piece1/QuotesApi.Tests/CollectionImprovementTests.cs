using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using Xunit;

namespace QuotesApi.Tests;

// Checks the improvements carried over from Day 1 Piece 7's mentor review.
public class CollectionImprovementTests
{
    private static readonly DateTimeOffset FixedTime =
        new(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CollectionRejectsOwnerIdThatIsNotPositive(int ownerId)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Collection("Favorites", ownerId));

        Assert.Equal("ownerId", exception.ParamName);
    }

    [Fact]
    public void ItemsWithTheSameValuesAreEqual()
    {
        var first = new Collection("Favorites", 1);
        var second = new Collection("Other list", 2);

        first.AddItem(5, FixedTime);
        second.AddItem(5, FixedTime);

        Assert.Equal(first.Items.Single(), second.Items.Single());
    }

    [Fact]
    public async Task CreateWithInvalidOwnerReturnsOwnerErrorAndSavesNothing()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDatabaseAsync(connection);
        var service = CreateService(db);

        var result = await service.CreateAsync("Favorites", 0, CancellationToken.None);

        Assert.Null(result.Collection);
        Assert.Equal(CollectionError.InvalidOwnerId, result.Error);
        Assert.Empty(db.Collections);
    }

    [Fact]
    public async Task GetReturnsSavedCollectionWithItemsOrNullWhenMissing()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = await CreateDatabaseAsync(connection);
        var quote = new Quote { Author = "Test Author", Text = "A test quote" };
        await db.Quotes.AddAsync(quote);
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var created = await service.CreateAsync("Favorites", 1, CancellationToken.None);
        await service.AddItemAsync(created.Collection!.Id, quote.Id, CancellationToken.None);
        db.ChangeTracker.Clear();

        var found = await service.GetAsync(created.Collection.Id, CancellationToken.None);
        var missing = await service.GetAsync(999, CancellationToken.None);

        Assert.NotNull(found);
        var item = Assert.Single(found.Items);
        Assert.Equal(quote.Id, item.QuoteId);
        Assert.Equal(FixedTime, item.AddedAt);
        Assert.Null(missing);
    }

    private static async Task<QuotesDbContext> CreateDatabaseAsync(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new QuotesDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private static CollectionService CreateService(QuotesDbContext db) =>
        new(
            new CollectionRepository(db, NullLogger<CollectionRepository>.Instance),
            new QuoteRepository(db, NullLogger<QuoteRepository>.Instance),
            new FixedClock(FixedTime),
            NullLogger<CollectionService>.Instance);

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
