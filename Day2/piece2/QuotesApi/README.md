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

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories and `QuotesDbContext` are scoped to a request.
- `IClock` is a singleton. `SystemClock` supplies the UTC time used when adding
  an item to a collection.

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
also check that a cancelled collection request reaches the repository and does
not complete.

## Cancellation

Collection endpoints pass the request cancellation token through the service
and repository to EF Core. Request cancellation is propagated instead of
being handled as an unexpected server error. Startup migrations use the
application shutdown token.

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
