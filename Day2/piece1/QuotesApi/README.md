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
verify that the time from a fake clock is stored with a collection item.

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/quotes?page=1&size=10` | List quotes |
| GET | `/api/quotes/{id}` | Get a quote |
| POST | `/api/quotes` | Create a quote: `{"author":"Test Author","text":"A test quote"}` |
| DELETE | `/api/quotes/{id}` | Delete a quote |
| POST | `/api/collections` | Create a collection: `{"name":"My Favorites","ownerId":1}` |
| POST | `/api/collections/{id}/items` | Add an existing quote: `{"quoteId":1}` |
| DELETE | `/api/collections/{id}/items/{quoteId}` | Remove a quote from a collection without deleting the quote |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.

Deleting a quote through the quote endpoint does not update existing
collections, so a collection may retain an ID for a deleted quote. `OwnerId`
is stored as data; this API does not provide authentication or authorization.
