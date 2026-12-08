# Day 2, Piece 2: Request Cancellation

The Collection endpoints pass the request cancellation token to the service,
which passes it to the repositories and EF Core. The service already supported
this flow in piece1; piece2 adds cancellation-aware middleware and an endpoint
test. Startup migrations use the application shutdown token.

## Cancellation-aware service code

The endpoint test below exercises this method from
[CollectionService.cs](QuotesApi/Services/CollectionService.cs):

```csharp
public async Task<CollectionResult> CreateAsync(
    string? name, int ownerId, CancellationToken cancellationToken)
{
    if (name is null)
    {
        return CollectionResult.Failure(
            CollectionError.InvalidName,
            "Name must contain between 3 and 80 characters after trimming.");
    }

    Collection collection;
    try
    {
        collection = new Collection(name, ownerId);
    }
    catch (ArgumentException)
    {
        return CollectionResult.Failure(
            CollectionError.InvalidName,
            "Name must contain between 3 and 80 characters after trimming.");
    }

    await collections.AddAsync(collection, cancellationToken);
    logger.LogInformation("Created collection {CollectionId}", collection.Id);
    return CollectionResult.Success(collection);
}
```

The same file contains the cancellation-aware add-item and remove-item methods.

## Endpoint cancellation test

From [CancellationTests.cs](QuotesApi.Tests/CancellationTests.cs). The test
waits until the repository starts, cancels the request, and verifies that the
repository observed cancellation and did not complete.

```csharp
[Fact]
public async Task CancellingRequestStopsCollectionCreation()
{
    using var testTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await using var connection = new SqliteConnection("Data Source=:memory:");
    await connection.OpenAsync(testTimeout.Token);
    var repository = new BlockingCollectionRepository();

    using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<QuotesDbContext>();
            services.RemoveAll<DbContextOptions<QuotesDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
            services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(connection));
            services.RemoveAll<ICollectionRepository>();
            services.AddSingleton<ICollectionRepository>(repository);
        });
    });
    using var client = factory.CreateClient();
    using var cancellation = new CancellationTokenSource();

    try
    {
        var request = client.PostAsJsonAsync(
            "/api/collections",
            new { name = "Favorites", ownerId = 1 },
            cancellation.Token);

        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await repository.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(repository.Completed);
    }
    finally
    {
        repository.Release.TrySetResult();
    }
}

private sealed class BlockingCollectionRepository : ICollectionRepository
{
    public TaskCompletionSource Started { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource CancellationObserved { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Completed { get; private set; }

    public async Task<Collection> AddAsync(Collection collection, CancellationToken cancellationToken)
    {
        Started.TrySetResult();
        try
        {
            await Release.Task.WaitAsync(cancellationToken);
            Completed = true;
            return collection;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            CancellationObserved.TrySetResult();
            throw;
        }
    }

    public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
```

The test uses the real endpoint and service, but a controlled test repository.
It does not prove that SQLite can interrupt every query immediately. A client
that disconnects may not receive a 499 response, so this test verifies that the
operation did not complete instead.

## Run the tests

With the .NET 10 SDK installed, from the `QuotesApi.Tests` directory:

```powershell
dotnet test
```
