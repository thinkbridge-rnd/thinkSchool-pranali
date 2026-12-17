# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes.

## Run locally

Install the .NET 10 SDK, open a terminal in this directory, and run:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies
migrations to the SQLite database configured in `appsettings.json`. A fresh
checkout starts with an empty database; local database files are not included
in Git.

Piece 3 uses the same port, so run only one of the two APIs at a time.

## Rich Quote model

`Quote` ([Quote.cs](Models/Quote.cs)) protects its own rules:

- The constructor is private, so code outside the class cannot write
  `new Quote { ... }`. EF Core still uses it to load rows.
- `Author`, `Text` and `IsDeleted` have private setters. `Text` cannot change
  after the quote is created.
- `Quote.Create(author, text)` is the only way to make a new quote. It trims
  both values, then checks author 1-200 characters and text 1-1000 characters.
- `Create` does not throw. It returns a `QuoteCreateResult`: either the new
  `Quote`, or a list of `DomainError` values (one per invalid field).

The POST endpoint calls `Quote.Create`. If the result has errors, the endpoint
returns `400 Bad Request` with a validation problem keyed by `author` and
`text`. The request DTO has no validation attributes, so the rules live in one
place.

## Soft delete

`DELETE /api/quotes/{id}` calls `quote.SoftDelete()`, which sets `IsDeleted` to
`true`. The row stays in the database.

`QuotesDbContext` registers a global query filter,
`HasQueryFilter(q => !q.IsDeleted)`, so EF Core adds the check to every query on
`Quotes`. The repository does not repeat it. Listing skips deleted quotes, and
getting a deleted quote by ID returns `404`. Deleting it again also returns
`404`. A deleted quote cannot be added to a collection, because the collection
service looks quotes up through the same repository method.

The filter changes queries, not the database schema, so it needs no migration.

The `AddQuoteIsDeleted` migration adds the `IsDeleted` column with a default of
`false`, so existing quotes stay visible.

## Dependency injection

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories and `QuotesDbContext` are scoped to a request.
- `IClock` is a singleton. `SystemClock` supplies the UTC time used when adding
  an item to a collection.

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Run tests

From this directory:

```powershell
cd ..\Tests.Domain
dotnet test
```

The domain tests check the Collection rules without starting the API or using a
database.

## Cancellation

Collection endpoints pass the request cancellation token through the service
and repository to EF Core. Request cancellation is propagated instead of
being handled as an unexpected server error. Startup migrations use the
application shutdown token.

## Endpoints

| Method | Path                                    | Purpose                                                                                 |
| ------ | --------------------------------------- | --------------------------------------------------------------------------------------- |
| GET    | `/api/quotes?page=1&size=10`            | List quotes                                                                             |
| GET    | `/api/quotes/{id}`                      | Get a quote                                                                             |
| POST   | `/api/quotes`                           | Create a quote through `Quote.Create`: `{"author":"Test Author","text":"A test quote"}` |
| DELETE | `/api/quotes/{id}`                      | Soft-delete a quote (sets `IsDeleted`; the row is kept)                                 |
| POST   | `/api/collections`                      | Create a collection: `{"name":"My Favorites","ownerId":1}`                              |
| POST   | `/api/collections/{id}/items`           | Add an existing quote: `{"quoteId":1}`                                                  |
| DELETE | `/api/collections/{id}/items/{quoteId}` | Remove a quote from a collection without deleting the quote                             |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.

Soft-deleting a quote does not update existing collections, so a collection
may keep the ID of a deleted quote. `OwnerId`
is stored as data; this API does not provide authentication or authorization.

---

## Manual verification: global query filter

After soft-deleting quote ID 1:

- `GET /api/quotes/1` returned `404 Not Found`.
- `GET /api/quotes?page=1&size=10` returned `200 OK` with an empty array (`[]`).

This confirms that the global query filter excludes soft-deleted quotes
from both individual lookups and list queries.
curl proof
1.curl.exe -i http://localhost:5183/api/quotes/1
HTTP/1.1 404 Not Found
Content-Length: 0
Date: Thu, 17 Dec 2026 05:09:20 GMT
Server: Kestrel

2.> curl.exe -i "http://localhost:5183/api/quotes?page=1&size=10"
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Date: Thu, 17 Dec 2026 05:10:33 GMT
Server: Kestrel
Transfer-Encoding: chunked

[]
