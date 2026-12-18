# Day 1 – Piece 3: Quotes API (ASP.NET Core 10 Minimal API, EF Core, SQLite)

## Objective

Build an ASP.NET Core 10 Minimal API that stores quotes in SQLite through EF Core and exposes:

| Method | Route                                                        | Result                                                                                              |
| ------ | ------------------------------------------------------------ | --------------------------------------------------------------------------------------------------- |
| GET    | `/api/quotes?page=N&size=N`                                  | 200 with a page of quotes and the total count; 400 if `page < 1` or `size` is not between 1 and 100 |
| POST   | `/api/quotes` with body `{ "author": "...", "text": "..." }` | 201 with the created quote; 400 with validation errors                                              |
| GET    | `/api/quotes/{id}`                                           | 200, or 404 if the quote does not exist                                                             |
| DELETE | `/api/quotes/{id}`                                           | 204, or 404 if the quote does not exist                                                             |

## Project structure

| Path                                               | Purpose                                                                                               |
| -------------------------------------------------- | ----------------------------------------------------------------------------------------------------- |
| `QuotesApi/Program.cs`                             | Startup: `AddInfrastructure()`, exception middleware, `ApplyMigrationsAsync()`, `MapQuoteEndpoints()` |
| `QuotesApi/Extensions/InfrastructureExtensions.cs` | Registers the SQLite `DbContext` and the scoped `IQuoteRepository`; applies migrations at startup     |
| `QuotesApi/Extensions/QuoteEndpointExtensions.cs`  | The four endpoints and the request validation                                                         |
| `QuotesApi/Repositories/`                          | `IQuoteRepository` and its EF Core implementation, with cancellation tokens and structured logging    |
| `QuotesApi/DTOs/`                                  | `CreateQuoteRequest` (request body) and `PagedResponse<T>` (list response)                            |
| `QuotesApi/Middleware/ExceptionMiddleware.cs`      | Turns exceptions into `ProblemDetails` responses                                                      |
| `QuotesApi/Migrations/`                            | EF Core migration that creates the `Quotes` table                                                     |
| `QuotesApi/curl-results.txt`                       | Raw curl output (the same output is shown below)                                                      |

## Validation rules

- `author`: 2–100 characters.
- `text`: 3–1000 characters.
- Both are checked in the POST endpoint, and all errors are returned together through `Results.ValidationProblem`.

## List response

The list endpoint returns the page of quotes together with the total number of quotes, so a client can work out how many pages there are (`ceil(totalCount / size)`):

```json
{
  "items": [{ "id": 1, "author": "Albert Einstein", "text": "Keep moving." }],
  "page": 1,
  "size": 1,
  "totalCount": 2
}
```

## How to run

```powershell
cd Day1/piece3/QuotesApi
dotnet run --launch-profile http
```

The API listens on `http://localhost:5183`. On startup it applies the migrations, which creates `quotes.db` if it does not exist. The database file is local data and is ignored by Git.

In Windows PowerShell 5.1, use `curl.exe` (plain `curl` is an alias for `Invoke-WebRequest`), and send JSON bodies from a file, for example `--data "@quote.json"`, so that PowerShell does not strip the quotes.

## Changes after mentor review

1. **Total count.** The list endpoint returns `{ items, page, size, totalCount }` instead of a bare array.
2. **Validation attributes removed.** `[Required]` and `[StringLength]` on `CreateQuoteRequest` had no effect, because Minimal APIs do not run DataAnnotations validation unless it is configured. The checks in the POST endpoint were already doing the real validation, so the attributes were removed to keep one source of rules.
3. **400 instead of 500 for bad requests.** In the Development environment, Minimal APIs throw a `BadHttpRequestException` when the JSON body is malformed or a required query value such as `page` is missing. The exception middleware caught every exception and returned 500. It now returns the exception's own status code (400) with a `ProblemDetails` body. I reproduced this on the original code: both requests returned the same 500 response that appears in the earlier results, and the server log showed a `BadHttpRequestException` each time. The exact requests behind the two earlier 500s were not recorded, so this is very likely, but not proven, to be their cause.
4. **Clean evidence.** The earlier `curl-results.txt` was saved as UTF-16 and included PowerShell error noise. It has been regenerated as UTF-8 with `curl -s`.
5. **Folder and database.** The API moved from `Day1/piece2` into this `piece3` folder. `quotes.db` is no longer committed, and `*.db` files are ignored in the root `.gitignore`.

## Execution evidence

Run on 17 December 2026 against a fresh temporary SQLite database (Development environment), from Git Bash in `QuotesApi/`.

```text
### 1. List quotes (empty database)
$ curl -s -i "http://localhost:5183/api/quotes?page=1&size=10"

HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"items":[],"page":1,"size":10,"totalCount":0}

### 2. Create a quote (body from quote.json)
$ curl -s -i -X POST http://localhost:5183/api/quotes -H 'Content-Type: application/json' --data @quote.json

HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /api/quotes/1

{"id":1,"author":"Albert Einstein","text":"Keep moving."}

### 3. Create a second quote
$ curl -s -i -X POST http://localhost:5183/api/quotes -H 'Content-Type: application/json' --data '{"author":"Ada Lovelace","text":"That brain of mine is something more than merely mortal."}'

HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /api/quotes/2

{"id":2,"author":"Ada Lovelace","text":"That brain of mine is something more than merely mortal."}

### 4. List page 1 with size 1 (totalCount shows there are 2 quotes)
$ curl -s -i "http://localhost:5183/api/quotes?page=1&size=1"

HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"items":[{"id":1,"author":"Albert Einstein","text":"Keep moving."}],"page":1,"size":1,"totalCount":2}

### 5. List page 2 with size 1
$ curl -s -i "http://localhost:5183/api/quotes?page=2&size=1"

HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"items":[{"id":2,"author":"Ada Lovelace","text":"That brain of mine is something more than merely mortal."}],"page":2,"size":1,"totalCount":2}

### 6. Get quote by id
$ curl -s -i http://localhost:5183/api/quotes/1

HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8

{"id":1,"author":"Albert Einstein","text":"Keep moving."}

### 7. Create with invalid author and text (validation error)
$ curl -s -i -X POST http://localhost:5183/api/quotes -H 'Content-Type: application/json' --data '{"author":"","text":"Hi"}'

HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"author":["Author must contain 2–100 characters."],"text":["Quote text must contain 3–1000 characters."]}}

### 8. Create with malformed JSON (was 500 before the middleware fix)
$ curl -s -i -X POST http://localhost:5183/api/quotes -H 'Content-Type: application/json' --data '{author: Ada, text: Hello}'

HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"title":"The request is invalid.","status":400,"detail":"Failed to read parameter \"CreateQuoteRequest request\" from the request body as JSON.","instance":"/api/quotes"}

### 9. List without page and size (was 500 before the middleware fix)
$ curl -s -i http://localhost:5183/api/quotes

HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"title":"The request is invalid.","status":400,"detail":"Required parameter \"int page\" was not provided from query string.","instance":"/api/quotes"}

### 10. List with invalid size
$ curl -s -i "http://localhost:5183/api/quotes?page=1&size=0"

HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{"pagination":["Page must be positive and size must be between 1 and 100."]}}

### 11. Delete quote
$ curl -s -i -X DELETE http://localhost:5183/api/quotes/1

HTTP/1.1 204 No Content

### 12. Get deleted quote
$ curl -s -i http://localhost:5183/api/quotes/1

HTTP/1.1 404 Not Found
Content-Length: 0
```

The `Date`, `Server` and `Transfer-Encoding` headers are left out above to keep the output short. The complete output is in `QuotesApi/curl-results.txt`.
