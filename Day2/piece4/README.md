# Day 2, Piece 4: Rich Domain Model

## Assignment

Turn the anemic `Quote` entity into a rich domain model:

- Text must contain 1-1000 characters; author must contain 1-200 characters.
- Text cannot change after the quote is created.
- A quote can only be soft-deleted, through a flag.
- New quotes are built only through `Quote.Create(author, text)`, which returns
  either a valid quote or a domain error.
- The endpoint uses the rich model.
- [WHY.md](WHY.md) explains what the rich model gives over the anemic one.

This piece starts from the Piece 3 API. Only the quote code changes.

## What changed from Piece 3

| File                                                                                     | Change                                                                                                              |
| ---------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------- |
| [Models/Quote.cs](QuotesApi/Models/Quote.cs)                                             | Private constructor and setters, `Quote.Create`, `DomainError`, `QuoteCreateResult`, `IsDeleted` and `SoftDelete()` |
| [Extensions/QuoteEndpointExtensions.cs](QuotesApi/Extensions/QuoteEndpointExtensions.cs) | POST calls `Quote.Create` and returns `400` with the domain errors                                                  |
| [DTOs/CreateQuoteRequest.cs](QuotesApi/DTOs/CreateQuoteRequest.cs)                       | Validation attributes removed; the rules live in `Quote.Create`                                                     |
| [Data/QuotesDbContext.cs](QuotesApi/Data/QuotesDbContext.cs)                             | Global query filter `HasQueryFilter(q => !q.IsDeleted)` hides deleted quotes from every query                       |
| [Repositories/QuoteRepository.cs](QuotesApi/Repositories/QuoteRepository.cs)             | Delete calls `SoftDelete()`; reads rely on the global query filter                                                  |
| `Migrations/20261208123803_AddQuoteIsDeleted*.cs` and the model snapshot                 | Add the `IsDeleted` column, default `false`                                                                         |
| [WHY.md](WHY.md)                                                                         | Rich versus anemic model, with a bug scenario                                                                       |

The API README, [QuotesApi/README.md](QuotesApi/README.md), describes the model,
soft delete and all endpoints.

## Run it

With the .NET 10 SDK installed, from the `QuotesApi` directory:

```powershell
dotnet run --launch-profile http
```

Startup applies the migrations, including `AddQuoteIsDeleted`, to the local
SQLite file `quotes.db`.

## Try it

From another terminal (`curl.exe` in Windows PowerShell):

```powershell
# Valid quote: 201 Created
curl.exe -i -X POST http://localhost:5183/api/quotes -H "Content-Type: application/json" -d '{\"author\":\"Ada\",\"text\":\"Hello\"}'

# Empty author and text: 400 with an error for each field
curl.exe -i -X POST http://localhost:5183/api/quotes -H "Content-Type: application/json" -d '{\"author\":\"  \",\"text\":\"\"}'

# Soft-delete quote 1: 204 No Content
curl.exe -i -X DELETE http://localhost:5183/api/quotes/1

# The deleted quote is hidden: 404 Not Found
curl.exe -i http://localhost:5183/api/quotes/1
```

## Tests

`Tests.Domain` checks the domain rules without starting the API or using a
database. It holds two test classes:

- `CollectionTests`: the Collection rules carried over from Piece 3 (8 tests).
- [QuoteTests](Tests.Domain/QuoteTests.cs): the rich `Quote` model (23 tests).
  - Author and text at their limits (1 and 200, 1 and 1000) are accepted.
  - Blank (`null`, empty, whitespace) or too long values (201, 1001) return a
    single error for that field.
  - Values are trimmed before the length check, and inner spaces are kept.
  - Two invalid fields return both errors, author first, with the exact
    messages.
  - A new quote is not deleted; `SoftDelete()` sets `IsDeleted`, and calling it
    twice keeps it deleted.

```powershell
cd Tests.Domain
dotnet test
```

All 31 tests pass. The global query filter needs a database, so it is checked
manually instead (see [QuotesApi/README.md](QuotesApi/README.md)).

[xUnit.net 00:00:00.00] xUnit.net VSTest Adapter v3.1.4+50e68bbb8b (64-bit .NET 10.0.15)
[xUnit.net 00:00:00.09] Discovering: Tests.Domain
[xUnit.net 00:00:00.15] Discovered: Tests.Domain
[xUnit.net 00:00:00.18] Starting: Tests.Domain
[xUnit.net 00:00:00.43] Finished: Tests.Domain
Tests.Domain test net10.0 succeeded (1.3s)

Test summary: total: 31, failed: 0, succeeded: 31, skipped: 0, duration: 1.3s
Build succeeded with 8 warning(s) in 4.8s
