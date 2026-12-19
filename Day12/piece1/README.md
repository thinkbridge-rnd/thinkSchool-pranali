# Day 12, Task 1: Read Models and CQRS-lite

This project is the Day 12 submission for the Read Models and CQRS-lite exercise. It starts from the Day 7 Quotes API and separates the write path from the read path for quote-by-ID operations, using MediatR 12.5.0.

## 1. Project Overview

The Quotes API is an ASP.NET Core minimal API backed by Entity Framework Core. In this exercise:

- `POST /api/quotes` was changed to send a **command** through MediatR.
- `GET /api/quotes/{id}` was changed to send a **query** through MediatR and return a **read model**.
- `GET /api/quotes` and `DELETE /api/quotes/{id}` were not changed.

The goal was to make each operation's responsibility clear without changing any existing API contract.

## 2. What is CQRS-lite?

CQRS stands for Command Query Responsibility Segregation. The "lite" version used here keeps it simple:

- **Commands** change application data. A command handler validates the input, applies the business rules, and saves.
- **Queries** retrieve application data. A query handler reads only what is needed.
- **Read models** are the shapes that consumers receive. They are separate from database entities, so the response can contain exactly the fields the API promises.
- **Both paths can use the same database.** This project does exactly that.

This implementation does **not** use event sourcing, and it does **not** use separate read and write databases.

## 3. Architecture

```mermaid
flowchart LR
    subgraph Write["Command path (writes)"]
        P["POST /api/quotes"] --> C["CreateQuoteCommand"]
        C --> CH["CreateQuoteCommandHandler"]
        CH --> R["Existing IQuoteRepository"]
    end

    subgraph Read["Query path (reads)"]
        G["GET /api/quotes/{id}"] --> Q["GetQuoteDetailsQuery"]
        Q --> QH["GetQuoteDetailsQueryHandler"]
        QH --> L["AsNoTracking + Where + Select"]
        L --> RM["QuoteDetailsReadModel"]
    end

    R --> DB[("Same database<br/>(SQLite or SQL Server)")]
    L --> DB
```

Both paths read from and write to the same database through the same `QuotesDbContext`. The diagram separates them only to show the responsibilities.

## 4. Implementation Details

### MediatR and `ISender`

MediatR 12.5.0 provides the message dispatch. The endpoints do not call the handlers directly. They inject `ISender` and call `Send`:

```csharp
var result = await sender.Send(
    new CreateQuoteCommand(
        request.Author,
        request.Text,
        user.FindFirstValue(ClaimTypes.NameIdentifier)),
    cancellationToken);
```

Registration is one line in `Program.cs`:

```csharp
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(Program).Assembly));
```

This registers every handler in the API assembly and registers `ISender`.

### Command handler responsibilities (`CreateQuoteCommandHandler`)

- Validate the author and text, using the same rules and messages as before. Validation runs on the raw input, as it did before the refactoring.
- Return all validation errors together, before any owner check.
- Check the owner ID from the token. A missing owner returns 401.
- Trim the author and text, set `CreatedAt` from `IClock`, and save through the existing `IQuoteRepository.AddAsync`.

### Query handler responsibilities (`GetQuoteDetailsQueryHandler`)

- Log `Fetching quote with ID {QuoteId}`, the same message the repository logged before.
- Run one EF Core query that reads only the needed columns.
- Return `null` when no quote matches.

### Why `AsNoTracking()`

`AsNoTracking()` tells EF Core not to track the returned objects. A GET request does not change data, so tracking is unnecessary work. Without it, EF Core would keep a copy of each entity in its change tracker for the lifetime of the request.

### Why `Select()` projects into a read model

`Select()` makes the database return only the five columns the response needs. The handler builds a `QuoteDetailsReadModel` directly from the query result, so the full `Quote` entity is never loaded into memory. The read model also decouples the response shape from the entity: the API promises a specific JSON shape, and the read model is what defines it.

### Missing records

`FirstOrDefaultAsync` returns `null` when no row matches. The query handler returns that `null`, and the endpoint maps it to `404 Not Found` with no body. This is the same response the endpoint returned before the refactoring.

## 5. API Behaviour

### Endpoints changed for CQRS

| Method and route       | Path    | Access                                            | Responses                                                                                                                                                                                                 |
| ---------------------- | ------- | ------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `POST /api/quotes`     | Command | Requires `quotes.write` scope (`can-edit-quotes`) | `201 Created` with the saved quote and `Location: /api/quotes/{id}`. `400` ValidationProblem for invalid author or text. `401` if the token has no user ID. `401` or `403` from the authorization policy. |
| `GET /api/quotes/{id}` | Query   | Anonymous (no authorization)                      | `200 OK` with `id`, `author`, `text`, `createdByUserId`, `createdAt`. `404 Not Found` with no body if the quote does not exist.                                                                           |

### Endpoints left unchanged

| Method and route                 | Access                                                                                           | Responses                                                                                                                                |
| -------------------------------- | ------------------------------------------------------------------------------------------------ | ---------------------------------------------------------------------------------------------------------------------------------------- |
| `GET /api/quotes?page=1&size=10` | Anonymous                                                                                        | `200 OK` with a page of quotes. `400` ValidationProblem under the `pagination` key when `page` is below 1 or `size` is outside 1 to 100. |
| `DELETE /api/quotes/{id}`        | Requires `quotes.write` scope (`can-edit-quotes`), plus the owner check (`can-delete-own-quote`) | `204 No Content` on success. `404` if the quote does not exist. `403` if the caller is not the owner.                                    |

Both unchanged endpoints were compared line by line against the Day 7 source and match it.

### Validation rules (POST)

| Field    | Rule                            | Error key and message                                |
| -------- | ------------------------------- | ---------------------------------------------------- |
| `author` | Not blank, 2 to 100 characters  | `author`: "Author must contain 2–100 characters."    |
| `text`   | Not blank, 3 to 1000 characters | `text`: "Quote text must contain 3–1000 characters." |

Both rules run on the raw input. Values are trimmed only when the quote is saved. For example, `"  a  "` is five characters long, so it passes the length check, and it is saved as `"a"`. This behaviour is unchanged from Day 7.

## 6. Verification

| Check             | Result                           |
| ----------------- | -------------------------------- |
| API build         | Successful, 0 warnings, 0 errors |
| Integration tests | 21 passed, 0 failed, 0 skipped   |

`Quotes.Tests.Integration/QuotesCharacterizationTests.cs`.

### Screenshots

**API build result**

![API build succeeded with 0 warnings and 0 errors](evidence/api-build-success.png)

This screenshot shows the successful build of `QuotesApi` with no warnings and no errors.

**Integration test result**

![Integration tests: 21 passed, 0 failed, 0 skipped](evidence/integration-tests-passed.png)

This screenshot shows all 21 integration tests passing, including the characterization tests for the POST and GET-by-ID behaviour.

## 7. Project Structure

Relevant folders and files only:

```
Day12/piece1/
├── EXERCISE.md
├── README.md
├── QuotesApi/
│   ├── Application/
│   │   └── Quotes/
│   │       ├── Commands/
│   │       │   └── CreateQuote/
│   │       │       ├── CreateQuoteCommand.cs
│   │       │       └── CreateQuoteCommandHandler.cs
│   │       └── Queries/
│   │           └── GetQuoteDetails/
│   │               ├── GetQuoteDetailsQuery.cs
│   │               ├── GetQuoteDetailsQueryHandler.cs
│   │               └── QuoteDetailsReadModel.cs
│   ├── Extensions/
│   │   └── QuoteEndpointExtensions.cs
│   ├── Models/
│   │   └── Quote.cs
│   ├── Repositories/
│   │   ├── IQuoteRepository.cs
│   │   └── QuoteRepository.cs
│   ├── Data/
│   │   └── QuotesDbContext.cs
│   └── Program.cs
└── Quotes.Tests.Integration/
    ├── QuotesEndpointTests.cs
    └── QuotesCharacterizationTests.cs
```

## 8. Key Learning

This exercise demonstrates four things:

1. **Separation of concerns.** The POST endpoint now only maps HTTP to a command and the result back to HTTP. The handler owns validation, the owner check, and persistence, so each concern lives in one place.
2. **Command handling.** A command returns a result that describes the outcome (errors, unauthorized, or the created quote). The endpoint decides the HTTP status from that result.
3. **Read-model projections.** The GET-by-ID handler reads only the needed columns, without tracking, and returns a shape designed for the response.
4. **Keeping API contracts.** The routes, status codes, response bodies, validation messages, and authorization rules did not change. Characterization tests were written before the refactoring so that any change in behaviour would be caught.

### Known limitations

- MediatR is pinned to version 12.5.0 (Apache 2.0). Versions 13 and later use a commercial licence, so an upgrade needs a licensing decision first.
- `CreateQuoteRequest` contains DataAnnotations attributes (`[Required]`, `[StringLength]`). They are not enforced, because validation is done by the command handler. This predates Day 12 and was left unchanged.
- The `QuotesApi/README.md` file was copied from Day 7 and still describes the Day 7 project. This README is the Day 12 overview.
