# Day 10 – Piece 2: EF Core Query Translation and Projections

## Objective

1. Log the SQL that EF Core generates, using `LogTo()`.
2. Compare a query that loads **full `Quote` entities** with a **DTO projection** using `Select()`.
3. Demonstrate one **accidental client-side evaluation**.
4. Correct it so the **filtering happens in the database**.

The real SQL and console output are in [Results.md](Results.md).

## Setup

This piece reuses everything from [Piece 1](../piece1/EXERCISE.md). No new project, database or NuGet package was added.

- **Project:** `Day10/QuotesPerformance` (.NET 10 console app)
- **Package:** `Microsoft.EntityFrameworkCore.Sqlite` 10.0.16
- **Database:** the same SQLite file `quotes.db` with the same 10,000 deterministic quotes
- **Entity:** `Quote` with 6 columns: `Id`, `Author`, `Text`, `Category`, `Likes`, `CreatedUtc`

## How to run

From `Day10/QuotesPerformance`:

```powershell
dotnet run -c Release -- queries
```

The Task 1 commands are unchanged: `dotnet run -c Release` runs the change tracker demos, and `dotnet run -c Release -- bench` runs the benchmark.

## Implementation

All changes are in `Program.cs`. No Task 1 code was changed.

| Change                                                         | Purpose                                                                                  |
| -------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| New `queries` branch in the entry point                        | Runs the four Task 2 demos and stops, so the Task 1 demos and benchmark are not affected |
| `public record QuoteSummary(int Id, string Author, int Likes)` | The DTO for the projection: only the 3 columns we need                                   |
| `public static class QueryDemos`                               | Holds the four demo methods and the custom filter `IsPopular`                            |

### SQL logging

The `QuotesContext` from Task 1 already had a `logSql` option:

```csharp
if (logSql)
{
    options.LogTo(Console.WriteLine,
        [DbLoggerCategory.Database.Command.Name],
        LogLevel.Information);
}
```

Every Task 2 demo creates its context with `new QuotesContext(logSql: true)`. Then EF prints each SQL command it executes. The category filter keeps only the executed SQL, without other EF log messages.

## The four query demonstrations

### 1. Full entity query

```csharp
List<Quote> quotes = ctx.Quotes.AsNoTracking().ToList();
```

EF loads complete `Quote` objects, so the SQL selects **all 6 columns** for all 10,000 rows.

### 2. DTO projection

```csharp
List<QuoteSummary> summaries = ctx.Quotes
    .Select(q => new QuoteSummary(q.Id, q.Author, q.Likes))
    .ToList();
```

EF reads the `Select()` and asks the database for **only `Id`, `Author` and `Likes`**. A projection does not create `Quote` entities, so nothing is tracked, even without `AsNoTracking()`.

### 3. Accidental client-side evaluation (the mistake)

```csharp
private static bool IsPopular(Quote quote) => quote.Likes >= 900;   // plain C# method

List<Quote> popular = ctx.Quotes
    .AsNoTracking()
    .AsEnumerable()      // everything after this line runs in C#, not in SQL
    .Where(IsPopular)
    .ToList();
```

`AsEnumerable()` ends the SQL part of the query. EF sends `SELECT ... FROM "Quotes"` with **no `WHERE`**, the database returns **all 10,000 rows**, and `IsPopular` filters them **in application memory**. The result (1,000 quotes) is correct, but 9,000 rows were read, sent and created as objects for nothing.

### 4. Corrected: filtering in the database

```csharp
List<Quote> popular = ctx.Quotes
    .AsNoTracking()
    .Where(q => q.Likes >= 900)
    .ToList();
```

Now the condition is a simple LINQ expression on a mapped column, which EF can translate. The SQL contains `WHERE "q"."Likes" >= 900`, so the database returns **only the 1,000 matching rows**.

## Important concepts

### Query translation

EF Core does not run your LINQ in C#. It reads the LINQ **expression tree** and translates it into SQL. Only the final SQL runs in the database. That is why logging the SQL is the only reliable way to see what a query really does.

### `IQueryable` vs `IEnumerable`

|                              | `IQueryable<T>` (`ctx.Quotes`)       | `IEnumerable<T>` (after `AsEnumerable()`) |
| ---------------------------- | ------------------------------------ | ----------------------------------------- |
| Where it runs                | In the **database**, as SQL          | In **C#**, in application memory          |
| `Where`, `Select`, `OrderBy` | Become `WHERE`, `SELECT`, `ORDER BY` | Run on rows that were already downloaded  |
| Can call any C# method       | No, only what EF can translate       | Yes                                       |

Before AsEnumerable() or materialization with ToList() or ToArray(), LINQ operations on an EF Core IQueryable are processed by the EF Core query provider. Translatable operations become SQL. After AsEnumerable(), subsequent LINQ operations run in C# when the query is enumerated.

### Client-side vs server-side evaluation

- **Server-side evaluation:** the database does the work (filtering, sorting, counting) and sends only the result.
- **Client-side evaluation:** the app downloads data and does the work in C#.

**Why EF did not just throw an error here:** if you write `ctx.Quotes.Where(IsPopular)` directly, EF Core 3.0 and later **throws** an `InvalidOperationException` ("could not be translated"). EF refuses to switch to memory silently. `AsEnumerable()` tells EF "_I_ want to continue in C#", so EF accepts it. That is what makes it an _accidental_ performance bug: the code works and the result is correct, and only the SQL log shows the problem.

**How to fix it:** use conditions EF can translate, such as comparisons, `Contains`, `StartsWith` and arithmetic on mapped properties. Put them **before** `AsEnumerable()` or `ToList()`.

### Projections

A projection (`Select` into a DTO or an anonymous type) tells EF exactly which columns to read. This means:

- less data read from disk and sent over the network,
- smaller objects in memory,
- no change tracking, because DTOs are not entities.

## When to use DTO projections

**Use a DTO projection** when the data is **read-only** and you need **only some columns**. Typical cases are API responses, lists, dropdowns, reports and exports.

**Load full entities** when you will **change or delete** them and call `SaveChanges()`, because Changes to tracked entities are automatically detected by EF Core and persisted by SaveChanges(). Detached entities must be explicitly attached or otherwise marked for updating before their changes can be persisted. Also load them when you need the entity's own behaviour (its methods and rules).
