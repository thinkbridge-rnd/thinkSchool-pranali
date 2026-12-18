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
  `DbContext` is not thread-safe. See the [piece README](../README.md#service-lifetimes).

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Run tests

From this directory:

```powershell
cd ..\QuotesApi.Tests
dotnet test
```

The tests check the service lifetimes and use an in-memory SQLite database to
verify that the time from a fake clock is stored with a collection item. They
also cover the quote count, 400 for bad requests, the owner ID rule, value
equality of collection items, and reading a collection back.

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

This piece was copied from Day 1 Piece 7 before the Day 1 reviews were
finished, so these fixes were added afterwards. The clock and the service
lifetimes of this piece were kept as they were.

- From Piece 3: 400 instead of 500 for bad requests, a total count in the
  quote list, and no unused validation attributes on `CreateQuoteRequest`.
- From Piece 7: `GET /api/collections/{id}`, 201 Created with a `Location`
  header, `CollectionItem` as a record (equal by value), and a positive
  owner ID rule.

## Evidence

Run on 18 December 2026 against a fresh, empty database. Response bodies
shortened.

| # | Request | Status | Response |
| --- | --- | --- | --- |
| 1 | `GET /api/quotes?page=1&size=10` | 200 | `{"items":[],"page":1,"size":10,"totalCount":0}` |
| 2 | `POST /api/quotes` `{"author":"Albert Einstein","text":"Keep moving."}` | 201 | `Location: /api/quotes/1` |
| 3 | `GET /api/quotes?page=1&size=1` | 200 | `items` holds quote 1, `"totalCount":1` |
| 4 | `GET /api/quotes?size=10` (no `page`) | 400 | `Required parameter "int page" was not provided from query string.` |
| 5 | `POST /api/collections` `{"name":"  My Favorites  ","ownerId":1}` | 201 | `Location: /api/collections/1`, name trimmed to `"My Favorites"` |
| 6 | `GET /api/collections/1` | 200 | `{"id":1,"name":"My Favorites","ownerId":1,"items":[]}` |
| 7 | `POST /api/collections/1/items` `{"quoteId":1}` | 200 | `items: [{"quoteId":1,"addedAt":"..."}]` (time from `IClock`) |
| 8 | Same request again | 409 | `The quote is already in this collection.` |
| 9 | `POST /api/collections/1/items` `{"quoteId":999}` | 404 | `Quote not found.` |
| 10 | `DELETE /api/collections/1/items/1` | 204 | (empty) |
| 11 | Same request again | 404 | `Quote is not in this collection.` |
| 12 | `GET /api/collections/1` | 200 | `items: []` |
| 13 | `POST /api/collections` `{"name":"My Favorites","ownerId":0}` | 400 | `ownerId: Owner ID must be positive.` |
| 14 | `POST /api/collections` `{"name":"ab","ownerId":1}` | 400 | `name: Name must contain between 3 and 80 characters after trimming.` |
| 15 | `POST /api/collections` `{"name":"My Favorites"}` | 400 | `ownerId: Owner ID is required.` |
| 16 | `POST /api/collections` with malformed JSON `{"name":` | 400 | `The request is invalid.` |
| 17 | `GET /api/collections/999` | 404 | (empty) |

To repeat these in PowerShell, save each body to a file (for example
`Set-Content collection.json '{"name":"My Favorites","ownerId":1}' -Encoding ascii`)
and send it with `--data "@collection.json"`; JSON typed directly into the
command line breaks PowerShell's quoting.
