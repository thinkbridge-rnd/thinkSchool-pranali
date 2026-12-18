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

## Service lifetimes

| Lifetime  | Meaning                                                                    | Used for                                                       |
| --------- | -------------------------------------------------------------------------- | -------------------------------------------------------------- |
| Transient | A new instance every time it is resolved.                                  | `ICollectionService`                                           |
| Scoped    | One instance per request, shared within that request, not across requests. | `QuotesDbContext`, `IQuoteRepository`, `ICollectionRepository` |
| Singleton | One instance shared across all requests for the application's lifetime.    | `IClock`                                                       |

### Why a scoped `DbContext` must not go into a singleton

A singleton is created once and kept until the application stops. If it took
`QuotesDbContext` in its constructor, it would keep the first context it got
forever, so every request would share that one context. This is dangerous
because:

- A `DbContext` is not thread-safe. Two requests using it at the same time can
  fail with "A second operation was started on this context instance".
- Its change tracker keeps every entity it has loaded, so memory keeps growing
  and later requests can see stale data instead of what is in the database.
- In the Development environment, ASP.NET Core validates scopes, so this
  mistake throws "Cannot consume scoped service … from singleton" when the app
  starts or the service is resolved, instead of failing silently in production.

That is why `IClock` can be a singleton (it holds no state and depends on nothing scoped), while the repositories that use `QuotesDbContext` are scoped.
The lifetime test builds the container with `ValidateScopes = true`, and it
checks that resolving `ICollectionService` outside a scope throws,
because it depends on scoped repositories.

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
