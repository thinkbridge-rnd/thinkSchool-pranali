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

## Dependency injection

- `ICollectionService` is transient: a new instance every time it is resolved.
- The repositories and `QuotesDbContext` are scoped: one instance per request,
  shared within that request, not across requests.
- `IClock` is a singleton: one instance shared across all requests for the
  application's lifetime. `SystemClock` supplies the UTC time used when adding
  an item to a collection.
- A scoped `DbContext` must never be injected into a singleton. The singleton
  would keep one context forever and share it across requests, and a
  `DbContext` is not thread-safe. See the [Day 2 Piece 1 README](../../piece1/README.md#service-lifetimes).

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Run tests

Piece 3 has two test projects. From this directory:

```powershell
cd ..\Tests.Domain
dotnet test
```

The domain tests check the Collection rules without starting the API or using a
database.

```powershell
cd ..\QuotesApi.Tests
dotnet test
```

The API tests check the service lifetimes and use an in-memory SQLite database to
verify that the time from a fake clock is stored with a collection item. They
also cover the quote count, 400 for bad requests, the owner ID rule, value
equality of collection items, and reading a collection back. They also check
that a cancelled collection request reaches the repository and does not
complete.

## Cancellation

Collection endpoints pass the request cancellation token through the service
and repository to EF Core. Request cancellation is propagated instead of
being handled as an unexpected server error. Startup migrations use the
application shutdown token.

## Endpoints

| Method | Path | Purpose | Responses |
| --- | --- | --- | --- |
| GET | `/api/quotes?page=1&size=10` | List quotes: `{"items":[...],"page":1,"size":10,"totalCount":1}` | 200, 400 |
| GET | `/api/quotes/{id}` | Get a quote | 200, 404 |
| POST | `/api/quotes` | Create a quote: `{"author":"Test Author","text":"A test quote"}` | 201, 400 |
| DELETE | `/api/quotes/{id}` | Delete a quote | 204, 404 |
| GET | `/api/collections/{id}` | Get a collection with its items | 200, 404 |
| POST | `/api/collections` | Create a collection: `{"name":"My Favorites","ownerId":1}` | 201 + `Location`, 400 |
| POST | `/api/collections/{id}/items` | Add an existing quote: `{"quoteId":1}` | 200, 400, 404, 409 |
| DELETE | `/api/collections/{id}/items/{quoteId}` | Remove a quote from a collection without deleting the quote | 204, 404, 409 |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters, the owner ID must be positive, and a collection can
hold up to 50 distinct quotes. Malformed JSON or a missing required query value
returns 400.

Deleting a quote through the quote endpoint does not update existing
collections, so a collection may retain an ID for a deleted quote. `OwnerId`
is stored as data; this API does not provide authentication or authorization.
Once login is added, the owner should come from the user's token instead of the
request body.

## Carried forward from Day 1

This piece builds on Day 2 Piece 2, which already includes these Day 1 fixes,
the clock, the service lifetimes and the cancellation changes. They were
carried into this piece unchanged.

- From Piece 3: 400 instead of 500 for bad requests, a total count in the
  quote list, and no unused validation attributes on `CreateQuoteRequest`.
- From Piece 7: `GET /api/collections/{id}`, 201 Created with a `Location`
  header, `CollectionItem` as a record (equal by value), and a positive
  owner ID rule.

## Evidence

The domain tests and their timing evidence are described in the
[piece README](../README.md).
