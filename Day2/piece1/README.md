# Day 2, Piece 1: Dependency Injection

## IClock interface

From [IClock.cs](QuotesApi/Services/IClock.cs):

```csharp
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
```

## Production implementation

From [SystemClock.cs](QuotesApi/Services/SystemClock.cs):

```csharp
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
```

## DI registration

From [InfrastructureExtensions.cs](QuotesApi/Extensions/InfrastructureExtensions.cs):

```csharp
services.AddScoped<IQuoteRepository, QuoteRepository>();
services.AddScoped<ICollectionRepository, CollectionRepository>();
services.AddTransient<ICollectionService, CollectionService>();
services.AddSingleton<IClock, SystemClock>();
```

`QuotesDbContext` is also scoped through `AddDbContext`. The collection service
receives the clock through constructor injection and passes its time to the
collection when adding an item.

## Test using a fake clock

The following test and fake clock are from
[ClockAndLifetimeTests.cs](QuotesApi.Tests/ClockAndLifetimeTests.cs). The test
uses an in-memory SQLite database and checks the time after reloading the item.

```csharp
[Fact]
public async Task AddingQuoteUsesFakeClockTime()
{
    var fixedTime = new DateTimeOffset(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);
    await using var connection = new SqliteConnection("Data Source=:memory:");
    await connection.OpenAsync();
    var options = new DbContextOptionsBuilder<QuotesDbContext>()
        .UseSqlite(connection)
        .Options;
    await using var db = new QuotesDbContext(options);
    await db.Database.EnsureCreatedAsync();

    var collection = new Collection("Favorites", 1);
    var quote = new Quote { Author = "Test Author", Text = "A test quote" };
    await db.Collections.AddAsync(collection);
    await db.Quotes.AddAsync(quote);
    await db.SaveChangesAsync();
    var collectionId = collection.Id;
    var quoteId = quote.Id;
    db.ChangeTracker.Clear();

    var service = new CollectionService(
        new CollectionRepository(db, NullLogger<CollectionRepository>.Instance),
        new QuoteRepository(db, NullLogger<QuoteRepository>.Instance),
        new FakeClock(fixedTime),
        NullLogger<CollectionService>.Instance);

    var result = await service.AddItemAsync(collectionId, quoteId, CancellationToken.None);

    Assert.NotNull(result.Collection);
    db.ChangeTracker.Clear();
    var savedCollection = await db.Collections.SingleAsync(c => c.Id == collectionId);
    var item = Assert.Single(savedCollection.Items);
    Assert.Equal(quoteId, item.QuoteId);
    Assert.Equal(fixedTime, item.AddedAt);
}

private sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; } = utcNow;
}
```

## Run the tests

With the .NET 10 SDK installed, from the `QuotesApi.Tests` directory:

```powershell
dotnet test
```

The test project also checks the registered service lifetimes. See the
[API README](QuotesApi/README.md) for running the application and its endpoints.
