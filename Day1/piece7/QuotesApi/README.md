# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes.
Day 1 Piece 7: a second aggregate, `Collection`, built with DDD basics,
EF Core owned types and a layered (onion) structure.

## Run locally

Install the .NET 10 SDK, open a terminal in this directory, and run:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies
migrations to the SQLite database configured in `appsettings.json`. A fresh
checkout starts with an empty database; local database files are not included
in Git.

## Where things are

| Folder | What it holds |
| --- | --- |
| `Models/` | `Collection` (aggregate root, enforces the rules), `CollectionItem` (value object), `Quote` |
| `Data/` | `QuotesDbContext`: items are owned types with the key collection ID + quote ID |
| `Repositories/` | `ICollectionRepository` / `CollectionRepository` (GetById, Add, Update, Delete) and the quote repository |
| `Services/` | `CollectionService`: loads the aggregate, calls `AddItem` / `RemoveItem`, saves, reports errors |
| `Extensions/` | Endpoints and setup (database, dependency injection, migrations) |
| `Middleware/` | Turns bad input into 400 and unexpected errors into 500 |

## Endpoints

| Method | Path | Purpose | Responses |
| --- | --- | --- | --- |
| GET | `/api/quotes?page=1&size=10` | List quotes: `{"items":[...],"page":1,"size":10,"totalCount":2}` | 200, 400 |
| GET | `/api/quotes/{id}` | Get a quote | 200, 404 |
| POST | `/api/quotes` | Create a quote: `{"author":"Test Author","text":"A test quote"}` | 201, 400 |
| DELETE | `/api/quotes/{id}` | Delete a quote | 204, 404 |
| GET | `/api/collections/{id}` | Get a collection with its items | 200, 404 |
| POST | `/api/collections` | Create a collection: `{"name":"My Favorites","ownerId":1}` | 201 + `Location`, 400 |
| POST | `/api/collections/{id}/items` | Add an existing quote: `{"quoteId":1}` | 200, 400, 404, 409 |
| DELETE | `/api/collections/{id}/items/{quoteId}` | Remove a quote from a collection (the quote itself is kept) | 204, 404, 409 |

## Rules the aggregate enforces

- Name is required and has 3 to 80 characters after trimming.
- Owner ID must be positive.
- At most 50 items per collection.
- No duplicate quote in a collection (the database key blocks it too).
- Items change only through `collection.AddItem` and `collection.RemoveItem`.
- `CollectionItem` is an immutable record, so two items with the same values are equal.

## Known limits

- `OwnerId` comes from the request body, so anyone can create a collection for
  any user. Once login is added it should come from the user's token instead.
- Deleting a quote through the quote endpoint does not update existing
  collections, so a collection may keep the ID of a deleted quote.

## Changes after mentor review

- Removed extras nobody used: endpoint metadata for Swagger (the project has
  no Swagger), duplicate logging in the repository, an unneeded "detached"
  check in `UpdateAsync`, and checks the aggregate already does.
- Added `GET /api/collections/{id}`.
- Creating a collection now returns 201 Created with a `Location` header.
- `CollectionItem` is now a record (equal by value). The table did not change,
  so no new migration was needed.
- The aggregate now rejects an owner ID of 0 or less.
- Malformed JSON used to return 500; it now returns 400 (same fix as Piece 3).
- Added short comments to every source file and the evidence below.

## Carried forward from Piece 3

Piece 7 was started from the Quotes API before Piece 3's review fixes, so
those fixes were copied in afterwards. The shared quote files now match
Piece 3 except for the code comments:

- The list endpoint returns `{ items, page, size, totalCount }` instead of a
  bare array (`PagedResponse<T>` and `CountAsync`).
- `[Required]` / `[StringLength]` removed from `CreateQuoteRequest`. Minimal
  APIs do not run them, and the endpoint already checks the same rules.
- Bad requests (malformed JSON, missing `page`) return 400 instead of 500.

## Evidence

Run on 17 December 2026 against a fresh, empty database
(`dotnet run --launch-profile http`). Response bodies shortened.

To repeat requests 1–8 in PowerShell, save each body to a file (for example
`Set-Content collection.json '{"name":"My Favorites","ownerId":1}' -Encoding ascii`)
and send it with `curl.exe -i -X POST http://localhost:5183/api/collections -H "Content-Type: application/json" --data "@collection.json"`.
Writing the JSON in the command line itself breaks PowerShell's quoting.

| # | Request | Status | Response |
| --- | --- | --- | --- |
| 1 | `POST /api/quotes` `{"author":"Albert Einstein","text":"Keep moving."}` | 201 | `Location: /api/quotes/1` |
| 2 | `POST /api/collections` `{"name":"  My Favorites  ","ownerId":1}` | 201 | `Location: /api/collections/1`, name trimmed to `"My Favorites"`, `items: []` |
| 3 | `GET /api/collections/1` | 200 | `{"id":1,"name":"My Favorites","ownerId":1,"items":[]}` |
| 4 | `POST /api/collections/1/items` `{"quoteId":1}` | 200 | `items: [{"quoteId":1,"addedAt":"..."}]` |
| 5 | Same request again | 409 | `The quote is already in this collection.` |
| 6 | `POST /api/collections/1/items` `{"quoteId":999}` | 404 | `Quote not found.` |
| 7 | `DELETE /api/collections/1/items/1` | 204 | (empty) |
| 8 | Same request again | 404 | `Quote is not in this collection.` |
| 9 | `GET /api/collections/1` | 200 | `items: []` |
| 10 | `POST /api/collections` `{"name":"ab","ownerId":1}` | 400 | `Collection name must contain between 3 and 80 characters.` |
| 11 | `POST /api/collections` `{"name":"My Favorites","ownerId":0}` | 400 | `Owner ID must be positive.` |
| 12 | `POST /api/collections` `{"name":"My Favorites"}` | 400 | `ownerId: Owner ID is required.` |
| 13 | `POST /api/collections` with malformed JSON `{"name":` | 400 | `The request is invalid.` (was 500 before the fix) |
| 14 | `GET /api/collections/999` | 404 | (empty) |
| 15 | Add quotes 1 to 51 to a new collection | 50 × 200, then 409 | `A collection cannot contain more than 50 items.` |
| 16 | `POST /api/quotes` with broken JSON (quoting split by PowerShell) | 400 | `The request is invalid.` (was 500 before the fix) |

Quote list checks after carrying the Piece 3 fixes forward, run on
18 December 2026 against a fresh, empty database:

| # | Request | Status | Response |
| --- | --- | --- | --- |
| 17 | `GET /api/quotes?page=1&size=10` (empty database) | 200 | `{"items":[],"page":1,"size":10,"totalCount":0}` |
| 18 | `GET /api/quotes?page=1&size=1` (after creating 2 quotes) | 200 | `items` holds quote 1, `"totalCount":2` |
| 19 | `GET /api/quotes?page=2&size=1` | 200 | `items` holds quote 2, `"totalCount":2` |
| 20 | `GET /api/quotes?size=10` (no `page`) | 400 | `Required parameter "int page" was not provided from query string.` |
| 21 | `POST /api/quotes` `{"author":"A","text":"Short author."}` | 400 | `author: Author must contain 2–100 characters.` |
