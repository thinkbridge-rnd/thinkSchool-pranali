# Day 2, Piece 4: Rich Domain Model

## Objective

Turn the anemic `Quote` entity, a class with public properties that anyone
could set, into a rich domain model that protects its own rules:

- Author must contain 1-200 characters; text must contain 1-1000 characters.
- Text cannot change after the quote is created.
- A quote can only be soft-deleted, through a flag.
- New quotes are built only through `Quote.Create(author, text)`, which returns
  either a valid quote or the domain errors.
- The endpoint uses the rich model.
- [WHY.md](WHY.md) explains what the rich model gives over the anemic one.

The rest of the API (collections, pagination, error handling, cancellation)
comes from the earlier Day 2 pieces; see [Builds on Piece 3](#builds-on-piece-3).

## The rich `Quote`

[Models/Quote.cs](QuotesApi/Models/Quote.cs):

| Rule | How the code enforces it |
| --- | --- |
| No invalid quote can be built | The constructor is private (EF Core uses it to load rows). `new Quote { ... }` does not compile outside the class |
| Only `Quote.Create` makes new quotes | `Quote.Create(author, text)` returns a `QuoteCreateResult`: either the `Quote`, or a list of `DomainError(Field, Message)`. It does not throw |
| Author 1-200, text 1-1000 characters | `Create` trims both values first, then checks the length. Spaces inside a value are kept |
| All errors at once | Both fields are checked before returning, so a request with a bad author and a bad text gets both errors |
| Text cannot change | `Author`, `Text` and `IsDeleted` have private setters, and no method changes `Text` |
| Soft delete only | `SoftDelete()` sets `IsDeleted = true`. Calling it again keeps the quote deleted |

Error messages:

| Field | Message |
| --- | --- |
| `author` | `Author must contain 1-200 characters.` |
| `text` | `Quote text must contain 1-1000 characters.` |

`POST /api/quotes` calls `Quote.Create`. If there are errors, it returns
`400 Bad Request` with a validation problem keyed by `author` and `text`.
`CreateQuoteRequest` has no validation attributes, so the rules live only in
`Quote.Create`.

## Soft delete and the global query filter

`DELETE /api/quotes/{id}` loads the quote, calls `SoftDelete()` and saves. The
row stays in the database with `IsDeleted = 1`.

[QuotesDbContext.cs](QuotesApi/Data/QuotesDbContext.cs) registers a global
query filter:

```csharp
modelBuilder.Entity<Quote>().HasQueryFilter(q => !q.IsDeleted);
```

EF Core adds this condition to every query on `Quotes`, so the repository does
not repeat it. As a result:

- `GET /api/quotes/{id}` for a deleted quote returns `404`.
- `GET /api/quotes` leaves deleted quotes out of `items` and out of
  `totalCount`.
- Deleting a quote that is already deleted returns `404`.
- A deleted quote cannot be added to a collection (`404`), because the
  collection service looks the quote up through the same repository.

The filter changes queries, not the schema, so it needs no migration. The
`AddQuoteIsDeleted` migration adds the `IsDeleted` column with a default of
`false`, so existing quotes stay visible.

## Builds on Piece 3

Piece 4 was first built from an early copy of Piece 3. The accepted changes
made to Day 2 Pieces 1-3 since then were carried in, without changing the
`Quote` model, the query filter or the migrations:

- **Pagination:** `GET /api/quotes?page=1&size=10` returns
  `{"items":[...],"page":1,"size":10,"totalCount":1}`. `totalCount` comes from
  `CountAsync`, which also goes through the query filter.
- **Bad requests:** malformed JSON or a missing `page`/`size` returns `400`
  instead of `500`; `ExceptionMiddleware` turns `BadHttpRequestException` into
  a `400` ProblemDetails. A page below 1 or a size outside 1-100 returns a
  `400` validation problem.
- **Collections:** `GET /api/collections/{id}`; creating a collection returns
  `201 Created` with a `Location` header; the owner ID must be positive
  (otherwise `400` with an `ownerId` error); `CollectionItem` is a record.
- **Unchanged from Pieces 1-2:** the `IClock` abstraction, the service
  lifetimes, and cancellation tokens passed from each endpoint to EF Core.
- **Tests:** the `QuotesApi.Tests` project and the improved `CollectionTests`.

The API README, [QuotesApi/README.md](QuotesApi/README.md), describes the
dependency injection and cancellation in more detail.

## Project structure

```
Day2/piece4/
├── README.md, WHY.md, AI_REFLECTION.md
├── QuotesApi/
│   ├── Models/          Quote (rich model), Collection, CollectionItem
│   ├── Data/            QuotesDbContext (query filter, collection mapping)
│   ├── Repositories/    QuoteRepository, CollectionRepository
│   ├── Services/        CollectionService, IClock, SystemClock
│   ├── Extensions/      Quote and collection endpoints, DI setup
│   ├── Middleware/      ExceptionMiddleware (400 / 500 ProblemDetails)
│   ├── DTOs/            Requests, CollectionResponse, PagedResponse
│   └── Migrations/      InitialCreate, AddCollections, AddQuoteIsDeleted
├── Tests.Domain/        QuoteTests, CollectionTests (no API, no database)
└── QuotesApi.Tests/     API, repository, middleware and cancellation tests
```

## Build and run

With the .NET 10 SDK installed:

```powershell
cd Day2\piece4\QuotesApi
dotnet build
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. Startup applies the three
migrations to the local SQLite file `quotes.db`, which is not in Git.

## Example requests

These are examples of how to call the API, with the response the code returns.
They are not recorded execution evidence.

Windows PowerShell 5.1 breaks JSON typed directly into `curl.exe`, so the
request bodies are written to files first. From another terminal:

```powershell
Set-Content quote.json '{"author":"Ada","text":"Hello"}' -Encoding ascii
Set-Content bad-quote.json '{"author":"  ","text":""}' -Encoding ascii
Set-Content collection.json '{"name":"Favorites","ownerId":1}' -Encoding ascii

curl.exe -i -X POST http://localhost:5183/api/quotes -H "Content-Type: application/json" --data "@quote.json"
curl.exe -i -X POST http://localhost:5183/api/quotes -H "Content-Type: application/json" --data "@bad-quote.json"
curl.exe -i "http://localhost:5183/api/quotes?page=1&size=10"
curl.exe -i -X DELETE http://localhost:5183/api/quotes/1
curl.exe -i http://localhost:5183/api/quotes/1
curl.exe -i "http://localhost:5183/api/quotes?page=1&size=10"
curl.exe -i -X POST http://localhost:5183/api/collections -H "Content-Type: application/json" --data "@collection.json"
```

| Request | Expected response |
| --- | --- |
| Create a valid quote | `201 Created`, `Location: /api/quotes/{id}` |
| Create with a blank author and empty text | `400`, with an `author` error and a `text` error |
| List quotes | `200`, `{"items":[...],"page":1,"size":10,"totalCount":...}` |
| Delete the quote | `204 No Content` |
| Get the deleted quote | `404 Not Found` |
| List quotes again | `200`, the deleted quote is not in `items` and not counted in `totalCount` |
| Create a collection | `201 Created`, `Location: /api/collections/{id}` |

Use the IDs the API returns; on a database that already has quotes, quote 1
may not be the one you just created.

## Manual HTTP Verification (PowerShell)

Unlike the examples above, this section records HTTP tests that were actually
run against the running API. They were rerun, and all passed, against the build
with the updated EF Core 10.0.16 packages, using a temporary SQLite database.

### Environment

| Item | Value |
| --- | --- |
| Application | ASP.NET Core Minimal API |
| Runtime | .NET 10 |
| EF Core packages | 10.0.16 (`Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Design`) |
| Base URL | `http://localhost:5183` |
| Testing tool | Windows PowerShell 5.1, `Invoke-WebRequest` |
| Database | Temporary SQLite database, `%TEMP%\piece4-manual.db` |

A temporary database was used so the manual test data stayed out of the normal
development database. It was set before starting the API:

```powershell
$env:ConnectionStrings__DefaultConnection = "Data Source=$env:TEMP\piece4-manual.db"
dotnet run --launch-profile http
```

### Results

| Test ID | Scenario | HTTP request | Expected status | Actual status | Result |
| --- | --- | --- | --- | --- | --- |
| Q1 | Create a valid quote | `POST /api/quotes` | 201 | 201 | Passed |
| Q2 | Create a quote with an empty author | `POST /api/quotes` | 400 | 400 | Passed |
| Q3 | Whitespace-only author and 1001-character text | `POST /api/quotes` | 400 | 400 | Passed |
| Q4 | Submit malformed JSON | `POST /api/quotes` | 400 | 400 | Passed |
| Q5 | Retrieve paginated quotes | `GET /api/quotes?page=1&size=10` | 200 | 200 | Passed |
| Q5b | Retrieve the page containing the new quote | `GET /api/quotes?page=1&size=100` | 200 | 200 | Passed |
| C1 | Create a collection | `POST /api/collections` | 201 | 201 | Passed |
| C2 | Retrieve the collection | `GET /api/collections/{id}` | 200 | 200 | Passed |
| C3 | Add the quote to the collection | `POST /api/collections/{id}/items` | 200 | 200 | Passed |
| D1 | Soft-delete the quote | `DELETE /api/quotes/{id}` | 204 | 204 | Passed |
| D2 | Retrieve the soft-deleted quote | `GET /api/quotes/{id}` | 404 | 404 | Passed |
| D3 | Check the deleted quote is excluded from the list | `GET /api/quotes?page=1&size=100` | 200 | 200 | Passed |

All 12 named checks passed. The baseline request described under
[How the tests were run](#how-the-tests-were-run) is not one of the 12.
Removing an item from a collection was not part of this manual run.

### Observed responses

**Quote created (Q1): `201 Created`**, with a `Location` header of
`/api/quotes/1`. The test author and text also carried a timestamp, shortened
here:

```json
{
  "id": 1,
  "author": "Piece4 Tester",
  "text": "Piece 4 manual check",
  "isDeleted": false
}
```

**Validation failure (Q3): `400 Bad Request`.** Both errors came back in the
same response (excerpt; the full body is a standard validation problem):

```json
{
  "status": 400,
  "errors": {
    "author": ["Author must contain 1-200 characters."],
    "text": ["Quote text must contain 1-1000 characters."]
  }
}
```

**Malformed JSON (Q4): `400 Bad Request`.** The API returned a structured
error response explaining that the request body could not be read into
`CreateQuoteRequest`, instead of a `500`.

**Pagination and soft delete (Q5b, D1-D3):** before the delete, the list
contained the new quote with `"totalCount": 1`. Then:

- `DELETE /api/quotes/1` returned `204 No Content`.
- `GET /api/quotes/1` returned `404 Not Found`.
- The same list page no longer contained the quote, and `totalCount` went back
  to `0`:

```json
{
  "items": [],
  "page": 1,
  "size": 100,
  "totalCount": 0
}
```

### How the tests were run

Each request was sent with `Invoke-WebRequest`, with JSON bodies:

| Request | Body |
| --- | --- |
| `POST /api/quotes` | `{"author":"...","text":"..."}` |
| `POST /api/collections` | `{"name":"...","ownerId":1}` |
| `POST /api/collections/{id}/items` | `{"quoteId":<id from Q1>}` |

The IDs returned by Q1 and C1 were reused in the later requests. One extra
`GET /api/quotes?page=1&size=1` before Q1 recorded the starting `totalCount`,
so the counts after creating and deleting could be compared with it.

### Summary

The manual tests confirmed, against the running API:

- quote creation and domain validation, with both errors returned together;
- `400` for malformed JSON instead of `500`;
- pagination with `totalCount`;
- creating and reading a collection, and adding a quote to it;
- soft delete: `204` on delete, `404` afterwards, and the quote left out of the
  list and `totalCount` by the global query filter.

## Tests

Run each project from `Day2\piece4`:

```powershell
cd Tests.Domain
dotnet test

cd ..\QuotesApi.Tests
dotnet test
```

### Tests.Domain (36 tests, no API and no database)

- [QuoteTests](Tests.Domain/QuoteTests.cs), 23 tests:
  - author and text at their limits (1 and 200, 1 and 1000) are accepted;
  - blank values (`null`, empty, spaces; for the author also tab and newline)
    and too-long values (201, 1001) return one error for that field;
  - values are trimmed before the length check, and inner spaces are kept;
  - an invalid author and text return both errors, author first, with the
    exact messages;
  - a new quote is not deleted; `SoftDelete()` sets `IsDeleted`, and calling
    it twice keeps it deleted.
- [CollectionTests](Tests.Domain/CollectionTests.cs), 13 tests: the Collection
  rules (name required and 3-80 characters, positive owner, at most 50 items,
  no duplicates, removing only existing items, item value equality), each
  checked with its error message.

### QuotesApi.Tests (14 tests)

| Test class | Tests | Checks |
| --- | --- | --- |
| `SoftDeleteQueryFilterTests` | 1 | The global query filter (below) |
| `QuoteListAndErrorTests` | 2 | Paging with `CountAsync`; a bad request becomes `400` |
| `CollectionImprovementTests` | 2 | An invalid owner saves nothing; reading a collection back |
| `ClockAndLifetimeTests` | 2 | Service lifetimes; the fake clock's time is stored |
| `CancellationTests` | 5 | Cancelling create, add item and remove item; the middleware passes cancellation on and still returns `500` for real errors |
| `EfCoreCancellationTests` | 2 | EF Core receives the request token and stops before running the command |

`SoftDeletedQuoteIsHiddenFromGetByIdListAndCount` uses an in-memory SQLite
database. It saves two quotes, soft-deletes one through
`QuoteRepository.DeleteAsync`, and then, with a new `DbContext`, checks that
the deleted quote is not returned by `GetByIdAsync`, not in
`GetQuotesAsync`, and not counted by `CountAsync`. A plain SQL query then
shows the row is still in the table with `IsDeleted = 1`, so it is the query
filter that hides it, not a hard delete.

### Results

| Project | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- |
| Tests.Domain | 36 | 36 | 0 | 0 |
| QuotesApi.Tests | 14 | 14 | 0 | 0 |
