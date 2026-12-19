# Day 12, Task 1: Read Models and CQRS-lite (MediatR)

This exercise takes the Day 7 Quotes API and separates its two quote operations:

- **Command:** `POST /api/quotes` changes data.
- **Query:** `GET /api/quotes/{id}` reads data and returns a read model.

Both still use the same database, the same `Quote` entity, and the same existing repository for writes. No event sourcing and no separate database were introduced.

The other endpoints (`GET /api/quotes` and `DELETE /api/quotes/{id}`) are unchanged.

---

## 1. Command Handler

The POST endpoint sends a command through `ISender` (MediatR 12.5.0). The handler contains the validation, owner check, trimming, timestamp and persistence logic.

### `Application/Quotes/Commands/CreateQuote/CreateQuoteCommand.cs`

```csharp
using MediatR;
using QuotesApi.Models;

namespace QuotesApi.Application.Quotes.Commands.CreateQuote;

// The data needed to create a quote. OwnerUserId is taken from the verified token,
// never from the request body. It is nullable so the handler can run validation
// before it checks the owner, which keeps the original order of checks.
public sealed record CreateQuoteCommand(string Author, string Text, string? OwnerUserId)
    : IRequest<CreateQuoteResult>;

// The outcome of the command. Exactly one of these is set:
// Errors (400), Unauthorized (401), or Quote (201).
public sealed record CreateQuoteResult
{
    public Quote? Quote { get; init; }

    public IDictionary<string, string[]>? Errors { get; init; }

    public bool Unauthorized { get; init; }
}
```

### `Application/Quotes/Commands/CreateQuote/CreateQuoteCommandHandler.cs`

```csharp
using MediatR;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Application.Quotes.Commands.CreateQuote;

public sealed class CreateQuoteCommandHandler(IQuoteRepository repository, IClock clock)
    : IRequestHandler<CreateQuoteCommand, CreateQuoteResult>
{
    public async Task<CreateQuoteResult> Handle(
        CreateQuoteCommand command, CancellationToken cancellationToken)
    {
        // 1. Validation. Same rules, messages and order as the original endpoint.
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.Author) ||
            command.Author.Length < 2 ||
            command.Author.Length > 100)
        {
            errors["author"] = ["Author must contain 2–100 characters."];
        }

        if (string.IsNullOrWhiteSpace(command.Text) ||
            command.Text.Length < 3 ||
            command.Text.Length > 1000)
        {
            errors["text"] = ["Quote text must contain 3–1000 characters."];
        }

        if (errors.Count > 0)
            return new CreateQuoteResult { Errors = errors };

        // 2. Owner check. Runs after validation, as before.
        if (string.IsNullOrEmpty(command.OwnerUserId))
            return new CreateQuoteResult { Unauthorized = true };

        // 3. Build the quote with the same trimming and server-side timestamp, then save it.
        var quote = new Quote
        {
            Author = command.Author.Trim(),
            Text = command.Text.Trim(),
            CreatedByUserId = command.OwnerUserId,
            // The creation time comes from the server clock (UTC), never from the request body.
            CreatedAt = clock.UtcNow
        };

        var created = await repository.AddAsync(quote, cancellationToken);

        return new CreateQuoteResult { Quote = created };
    }
}
```

**Handler responsibilities**

1. Validate `Author` and `Text` on the raw input, using the same rules as the original endpoint.
2. Return all validation errors together, before any owner check.
3. Check the owner ID from the token.
4. Trim the values, set `CreatedAt` from `IClock`, and save through `IQuoteRepository.AddAsync`.

---

## 2. Query and Read Model

The GET-by-ID endpoint sends a query through `ISender`. The handler reads only the columns the response needs, without change tracking, and returns a read model rather than the `Quote` entity.

### `Application/Quotes/Queries/GetQuoteDetails/GetQuoteDetailsQuery.cs`

```csharp
using MediatR;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

// Asks for one quote by its ID. Returns null when no quote has that ID.
public sealed record GetQuoteDetailsQuery(int Id) : IRequest<QuoteDetailsReadModel?>;
```

### `Application/Quotes/Queries/GetQuoteDetails/GetQuoteDetailsQueryHandler.cs`

```csharp
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

public sealed class GetQuoteDetailsQueryHandler(
    QuotesDbContext db,
    ILogger<GetQuoteDetailsQueryHandler> logger)
    : IRequestHandler<GetQuoteDetailsQuery, QuoteDetailsReadModel?>
{
    public async Task<QuoteDetailsReadModel?> Handle(
        GetQuoteDetailsQuery query, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Fetching quote with ID {QuoteId}", query.Id);

        // Read-only: no change tracking, and only the columns the response needs.
        return await db.Quotes
            .AsNoTracking()
            .Where(q => q.Id == query.Id)
            .Select(q => new QuoteDetailsReadModel(
                q.Id,
                q.Author,
                q.Text,
                q.CreatedByUserId,
                q.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
```

### `Application/Quotes/Queries/GetQuoteDetails/QuoteDetailsReadModel.cs`

```csharp
namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

// The data returned by GET /api/quotes/{id}. The property names and types match the
// Quote entity, so the JSON response is the same as before.
public sealed record QuoteDetailsReadModel(
    int Id,
    string Author,
    string Text,
    string? CreatedByUserId,
    DateTimeOffset CreatedAt);
```

**Query handler responsibilities**

1. Log the requested ID with the existing message.
2. Run one read-only EF Core query with `AsNoTracking()`, `Where()`, and `Select()`.
3. Return `null` when no row matches. The endpoint maps `null` to 404.

---

## 3. What Became Simpler?

"Separating commands and queries made writes responsible for validation and persistence, while reads use lightweight LINQ projections to return only the required data without tracking entities."

---

## 4. Verification Results

These results were reported by running the commands locally. They are not repeated here as results of any check made in this document.

| Check             | Result                                   |
| ----------------- | ---------------------------------------- |
| API build         | Successful, 0 warnings, 0 errors         |
| Integration tests | 21 total, 21 passed, 0 failed, 0 skipped |

The 21 tests are the 9 existing tests in `QuotesEndpointTests.cs` and the 12 cases in `QuotesCharacterizationTests.cs` (10 facts plus one theory with two cases). The characterization tests record the behaviour of the existing POST and GET-by-ID endpoints before and after the refactoring.
