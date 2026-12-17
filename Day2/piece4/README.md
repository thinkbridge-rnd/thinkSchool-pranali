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

| File | Change |
| --- | --- |
| [Models/Quote.cs](QuotesApi/Models/Quote.cs) | Private constructor and setters, `Quote.Create`, `DomainError`, `QuoteCreateResult`, `IsDeleted` and `SoftDelete()` |
| [Extensions/QuoteEndpointExtensions.cs](QuotesApi/Extensions/QuoteEndpointExtensions.cs) | POST calls `Quote.Create` and returns `400` with the domain errors |
| [DTOs/CreateQuoteRequest.cs](QuotesApi/DTOs/CreateQuoteRequest.cs) | Validation attributes removed; the rules live in `Quote.Create` |
| [Data/QuotesDbContext.cs](QuotesApi/Data/QuotesDbContext.cs) | Global query filter `HasQueryFilter(q => !q.IsDeleted)` hides deleted quotes from every query |
| [Repositories/QuoteRepository.cs](QuotesApi/Repositories/QuoteRepository.cs) | Delete calls `SoftDelete()`; reads rely on the global query filter |
| `Migrations/20261208123803_AddQuoteIsDeleted*.cs` and the model snapshot | Add the `IsDeleted` column, default `false` |
| [WHY.md](WHY.md) | Rich versus anemic model, with a bug scenario |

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

`Tests.Domain` holds the Collection domain tests carried over from Piece 3:

```powershell
cd Tests.Domain
dotnet test
```

There are no `Quote` tests yet; the assignment does not require them.
