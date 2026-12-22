using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using Xunit;

namespace QuotesApi.Tests;

public class ClockAndLifetimeTests
{
    [Fact]
    public async Task AddingQuoteUsesFakeClockTime()
    {
        using var testTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = testTimeout.Token;
        var fixedTime = new DateTimeOffset(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new QuotesDbContext(options);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var collection = new Collection("Favorites", 1);
        var quote = Quote.Create("Test Author", "A test quote").Quote!;
        await db.Collections.AddAsync(collection, cancellationToken);
        await db.Quotes.AddAsync(quote, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var collectionId = collection.Id;
        var quoteId = quote.Id;
        db.ChangeTracker.Clear();

        var service = new CollectionService(
            new CollectionRepository(db, NullLogger<CollectionRepository>.Instance),
            new QuoteRepository(db, NullLogger<QuoteRepository>.Instance),
            new FakeClock(fixedTime),
            NullLogger<CollectionService>.Instance);

        var result = await service.AddItemAsync(collectionId, quoteId, cancellationToken);

        Assert.NotNull(result.Collection);
        db.ChangeTracker.Clear();
        var savedCollection = await db.Collections.SingleAsync(c => c.Id == collectionId, cancellationToken);
        var item = Assert.Single(savedCollection.Items);
        Assert.Equal(quoteId, item.QuoteId);
        Assert.Equal(fixedTime, item.AddedAt);
    }

    [Fact]
    public void RegisteredServicesHaveExpectedLifetimes()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Data Source=:memory:"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        // AddAuthorization needs routing services, which the web host normally adds.
        services.AddRouting();
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();
        var first = firstScope.ServiceProvider;
        var second = secondScope.ServiceProvider;

        Assert.Same(first.GetRequiredService<IClock>(), second.GetRequiredService<IClock>());
        Assert.Same(first.GetRequiredService<IQuoteRepository>(), first.GetRequiredService<IQuoteRepository>());
        Assert.NotSame(first.GetRequiredService<IQuoteRepository>(), second.GetRequiredService<IQuoteRepository>());
        Assert.Same(first.GetRequiredService<QuotesDbContext>(), first.GetRequiredService<QuotesDbContext>());
        Assert.NotSame(first.GetRequiredService<QuotesDbContext>(), second.GetRequiredService<QuotesDbContext>());
        Assert.NotSame(first.GetRequiredService<ICollectionService>(), first.GetRequiredService<ICollectionService>());
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ICollectionService>());
    }

    private sealed class FakeClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
