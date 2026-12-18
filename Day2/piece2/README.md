# Day 2, Piece 2: Request Cancellation

## Objective

When a client cancels or disconnects, the work for that request should stop.
The request's cancellation token must flow from the HTTP request through the
endpoint, service and repository into EF Core, and cancellation must not be
reported as a server error.

This piece builds on [Day 2 Piece 1](../piece1/README.md) (the `IClock`
abstraction and service lifetimes). The API itself, its endpoints and its
dependency injection are described in the [API README](QuotesApi/README.md).

## Cancellation flow

```
HTTP request
 └─ HttpContext.RequestAborted
     └─ Endpoint parameter `CancellationToken cancellationToken`
         └─ CollectionService.CreateAsync / AddItemAsync / RemoveItemAsync(..., cancellationToken)
             ├─ ICollectionRepository.AddAsync / GetByIdAsync / UpdateAsync(..., cancellationToken)
             │   └─ EF Core: FirstOrDefaultAsync(..., cancellationToken) · SaveChangesAsync(cancellationToken)
             └─ IQuoteRepository.GetByIdAsync(..., cancellationToken)   (add-item checks the quote exists)
                 └─ EF Core: FirstOrDefaultAsync(..., cancellationToken)
```

## How it works

- **Endpoint:** Minimal APIs bind a `CancellationToken` parameter to
  `HttpContext.RequestAborted`, so each collection endpoint receives the
  request's token and passes it to the service.
- **Service and repositories:** every asynchronous method takes the token as
  its last parameter and passes it on. There is no `Task.Run`, `.Result` or
  `.Wait()`.
- **EF Core:** the repositories pass the token to `FirstOrDefaultAsync`,
  `ToListAsync` and `SaveChangesAsync`. `CollectionRepository.AddAsync` uses
  `Add` followed by `SaveChangesAsync(cancellationToken)`, because SQLite
  generates the key when the row is inserted.
- **Middleware:** `ExceptionMiddleware` handles exceptions in this order:
  1. `OperationCanceledException` while `RequestAborted` is cancelled: rethrown,
     because the client cancelled and this is not a server error.
  2. `BadHttpRequestException` (malformed JSON, missing required value): 400.
  3. Anything else: 500.
- **Startup:** migrations use the application shutdown token
  (`app.Lifetime.ApplicationStopping`).

## Service code

`AddItemAsync` from [CollectionService.cs](QuotesApi/Services/CollectionService.cs)
passes the same token to both repositories and to the save:

```csharp
public async Task<CollectionResult> AddItemAsync(
    int collectionId, int quoteId, CancellationToken cancellationToken)
{
    if (quoteId <= 0)
    {
        return CollectionResult.Failure(
            CollectionError.InvalidQuoteId, "Quote ID must be positive.");
    }

    var collection = await collections.GetByIdAsync(collectionId, cancellationToken);
    if (collection is null)
    {
        return CollectionResult.Failure(
            CollectionError.CollectionNotFound, "Collection not found.");
    }

    var quote = await quotes.GetByIdAsync(quoteId, cancellationToken);
    if (quote is null)
    {
        return CollectionResult.Failure(
            CollectionError.QuoteNotFound, "Quote not found.");
    }

    try
    {
        collection.AddItem(quoteId, clock.UtcNow);
    }
    catch (InvalidOperationException exception)
    {
        return CollectionResult.Failure(CollectionError.RuleViolation, exception.Message);
    }

    var conflict = await SaveChangesAsync(collection, cancellationToken);
    if (conflict is not null)
    {
        return conflict;
    }

    logger.LogInformation(
        "Added quote {QuoteId} to collection {CollectionId}", quoteId, collectionId);
    return CollectionResult.Success(collection);
}
```

`CreateAsync` and `RemoveItemAsync` in the same file follow the same pattern.

## Automated cancellation tests

### 1. Endpoint cancellation (create, add item, remove item)

From [CancellationTests.cs](QuotesApi.Tests/CancellationTests.cs). The test
runs the real HTTP pipeline, endpoint, middleware and service, with a test
repository that blocks in the first repository call each endpoint makes:
`AddAsync` for create, `GetByIdAsync` for add item and remove item.

```csharp
[Theory]
[InlineData("POST", "/api/collections", """{"name":"Favorites","ownerId":1}""", nameof(ICollectionRepository.AddAsync))]
[InlineData("POST", "/api/collections/1/items", """{"quoteId":1}""", nameof(ICollectionRepository.GetByIdAsync))]
[InlineData("DELETE", "/api/collections/1/items/1", null, nameof(ICollectionRepository.GetByIdAsync))]
public async Task CancellingRequestStopsCollectionOperation(
    string method, string path, string? body, string expectedRepositoryCall)
{
    // ... test host set up with the blocking repository ...
    var request = client.SendAsync(message, cancellation.Token);

    await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Assert.Equal(expectedRepositoryCall, repository.BlockedCall);
    cancellation.Cancel();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
    await repository.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Assert.False(repository.Completed);
}
```

For each endpoint it proves that the request reached the expected repository
method, that cancelling the client request cancelled the token the repository
received, and that the repository operation did not complete. The test waits
on signals, not on delays.

It does **not** prove that EF Core receives the token, because the repository
here is a test double. That is covered by the next test.

### 2. EF Core command-level cancellation

From [EfCoreCancellationTests.cs](QuotesApi.Tests/EfCoreCancellationTests.cs).
These tests use the real `CollectionRepository` with EF Core and an in-memory
SQLite database. A `DbCommandInterceptor` records the token EF Core passes to
the database command, cancels it, and stops the command before it runs:

```csharp
private void CancelBeforeRunning(CancellationToken cancellationToken)
{
    ReceivedToken = cancellationToken;
    cancellation.Cancel();
    cancellationToken.ThrowIfCancellationRequested();
}
```

| Test | Repository call | Checks |
| --- | --- | --- |
| `AddAsyncPassesTokenToEfCommandAndSavesNothingWhenCancelled` | `AddAsync` → `SaveChangesAsync` | `OperationCanceledException`; EF's command received the test's token; the command did not execute; no collection was saved |
| `GetByIdAsyncPassesTokenToEfCommandAndDoesNotRunQueryWhenCancelled` | `GetByIdAsync` → `FirstOrDefaultAsync` | `OperationCanceledException`; EF's command received the test's token; the query did not execute |

These tests prove that the repository's token reaches EF Core's
database-command layer and that a cancelled token stops the command before it
runs. They do **not** prove that SQLite can interrupt a command that is already
running; cancellation happens before execution on purpose.

### 3. Middleware

From [CancellationTests.cs](QuotesApi.Tests/CancellationTests.cs) and
[QuoteListAndErrorTests.cs](QuotesApi.Tests/QuoteListAndErrorTests.cs):

| Test | Proves |
| --- | --- |
| `MiddlewarePropagatesRequestCancellation` | A cancellation while `RequestAborted` is cancelled is rethrown, not turned into a 500 |
| `MiddlewareStillReturns500ForUnexpectedErrors` | A genuine server error still returns 500 |
| `BadRequestExceptionBecomes400InsteadOf500` | A bad request returns 400 |

## Test results

From the `QuotesApi.Tests` directory:

```powershell
dotnet test
```

Run on 18 December 2026:

```
Test summary: total: 16, failed: 0, succeeded: 16, skipped: 0, duration: 2.9s
```

The 8 build warnings are package-security notices (NU1902/NU1903) for
dependencies, not code warnings.

| Test class | Tests |
| --- | --- |
| `CancellationTests` | 5 (3 endpoint cases, 2 middleware) |
| `EfCoreCancellationTests` | 2 |
| `QuoteListAndErrorTests` | 2 |
| `CollectionImprovementTests` | 5 |
| `ClockAndLifetimeTests` | 2 |

## Endpoint execution evidence

Run on 18 December 2026 against a fresh, empty database
(`dotnet run --launch-profile http`). Request bodies were saved to files and
sent with `--data "@file"`, because JSON typed into the PowerShell command
line breaks its quoting. `Date`, `Server` and `Transfer-Encoding` headers are
left out.

Files used:

```powershell
Set-Content quote.json '{"author":"Albert Einstein","text":"Keep moving."}' -Encoding ascii
Set-Content collection.json '{"name":"My Favorites","ownerId":1}' -Encoding ascii
Set-Content item.json '{"quoteId":1}' -Encoding ascii
Set-Content broken.json '{"name":' -Encoding ascii
```

**1. Create a quote**

```
> curl.exe -i -X POST http://localhost:5183/api/quotes -H "Content-Type: application/json" --data "@quote.json"
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /api/quotes/1

{"id":1,"author":"Albert Einstein","text":"Keep moving."}
```

**2. Create a collection**

```
> curl.exe -i -X POST http://localhost:5183/api/collections -H "Content-Type: application/json" --data "@collection.json"
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /api/collections/1

{"id":1,"name":"My Favorites","ownerId":1,"items":[]}
```

**3. Get the collection**

```
> curl.exe -i http://localhost:5183/api/collections/1
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"id":1,"name":"My Favorites","ownerId":1,"items":[]}
```

**4. Add the quote**

```
> curl.exe -i -X POST http://localhost:5183/api/collections/1/items -H "Content-Type: application/json" --data "@item.json"
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"id":1,"name":"My Favorites","ownerId":1,"items":[{"quoteId":1,"addedAt":"2026-12-18T07:09:17.1160076+00:00"}]}
```

**5. Add the same quote again**

```
> curl.exe -i -X POST http://localhost:5183/api/collections/1/items -H "Content-Type: application/json" --data "@item.json"
HTTP/1.1 409 Conflict
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"The quote is already in this collection.","status":409}
```

**6. Remove the quote**

```
> curl.exe -i -X DELETE http://localhost:5183/api/collections/1/items/1
HTTP/1.1 204 No Content
```

**7. Remove it again**

```
> curl.exe -i -X DELETE http://localhost:5183/api/collections/1/items/1
HTTP/1.1 404 Not Found
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Quote is not in this collection.","status":404}
```

**8. Malformed JSON**

```
> curl.exe -i -X POST http://localhost:5183/api/collections -H "Content-Type: application/json" --data "@broken.json"
HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"title":"The request is invalid.","status":400,"detail":"Failed to read parameter \"CreateCollectionRequest request\" from the request body as JSON.","instance":"/api/collections"}
```

## What the evidence does not show

- A real client disconnect is not reproduced by hand: the endpoints finish too
  quickly to cancel one reliably with curl. Cancellation is shown by the
  automated tests above; the HTTP evidence shows the endpoints working normally.
- A client that disconnects does not receive a response, so there is no status
  code to show for a cancelled request.
- SQLite does not interrupt a command that is already running; the EF Core
  tests cancel before the command executes.
- The later calls in add item and remove item (`quotes.GetByIdAsync`,
  `UpdateAsync`) receive the same token in the code, but no test isolates them.
