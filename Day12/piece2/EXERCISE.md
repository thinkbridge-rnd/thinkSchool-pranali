# Day 12, Task 2: When to Reach for Dapper

**Status:** the Dapper implementation, the direct parity tests and the performance comparison are done. Two checks remain open: the SQLite `DateTimeOffset` mapping, and capturing the Dapper SQL at runtime. The EF Core SQL has been captured from runtime logs. The results below are local measurements, not conclusive production benchmarks.

---

## Assignment Requirements

| #   | Requirement                                                     | Status                                                                                             |
| --- | --------------------------------------------------------------- | -------------------------------------------------------------------------------------------------- |
| 1   | Preserve the existing EF Core query.                            | Done (unchanged)                                                                                   |
| 2   | Reimplement the selected read query using Dapper.               | Done                                                                                               |
| 3   | Compare the SQL generated or executed by both approaches.       | EF Core SQL captured from runtime logs; Dapper SQL verified from source (not captured at runtime). |
| 4   | Measure and compare execution time under equivalent conditions. | Done (SQL Server, local)                                                                           |
| 5   | Investigate SQLite `DateTimeOffset` mapping compatibility.      | Not done                                                                                           |
| 6   | Document any mapping issue and its solution, if one occurs.     | Not done (depends on 5)                                                                            |
| 7   | Write a practical rule for choosing EF Core or Dapper.          | Written (section 6)                                                                                |

---

## 1. Selected Query

The query is the read behind `GET /api/quotes/{id}`: one quote by primary key.

**Why this query:**

- It is a single-row read by primary key, so the SQL is small and easy to compare.
- Both versions return the same five columns into `QuoteDetailsReadModel`.

**Not chosen:** `GET /api/quotes` (paged list). Its paging SQL differs by provider and adds ordering and count questions.

---

## 2. EF Core Implementation (Preserved)

`Application/Quotes/Queries/GetQuoteDetails/GetQuoteDetailsQueryHandler.cs`

```csharp
return await db.Quotes
    .AsNoTracking()
    .Where(q => q.Id == query.Id)
    .Select(q => new QuoteDetailsReadModel(
        q.Id, q.Author, q.Text, q.CreatedByUserId, q.CreatedAt))
    .FirstOrDefaultAsync(cancellationToken);
```

- `AsNoTracking()` skips change tracking, because a read does not change data.
- The LINQ `Select` projects straight into `QuoteDetailsReadModel`.
- `FirstOrDefaultAsync()` returns `null` when no row matches.

---

## 3. Dapper Implementation

`Application/Quotes/Queries/GetQuoteDetailsDapper/GetQuoteDetailsDapperQueryHandler.cs`

```csharp
private const string Sql = """
    SELECT Id, Author, Text, CreatedByUserId, CreatedAt
    FROM Quotes
    WHERE Id = @Id
    """;

var connection = db.Database.GetDbConnection();

var command = new CommandDefinition(
    Sql,
    new { Id = query.Id },
    cancellationToken: cancellationToken);

return await connection.QueryFirstOrDefaultAsync<QuoteDetailsReadModel>(command);
```

- **Parameterised SQL:** `@Id` is passed as a parameter, not concatenated into the string.
- **`QueryFirstOrDefaultAsync()`:** maps the first row to `QuoteDetailsReadModel`, or returns `null`.
- **Shared SQL Server connection:** the connection comes from the `QuotesDbContext`, so both handlers use the same database and settings. The handler does not dispose it.
- **Not wired to an endpoint.** The HTTP route still uses the EF Core handler.

---

## 4. Test Setup

- **Database:** `quotes_benchmark` on SQL Server (`localhost,1433`), with 500 benchmark quotes. The connection string comes from the `QUOTES_BENCHMARK_CONNECTION` environment variable and is not stored in any file.
- **Tests:** `Quotes.Tests.Integration/BenchmarkReadParityTests.cs`. Both handlers are built directly with one `SqlServerQuotesDbContext` and `NullLogger<T>.Instance`.
- **Parity tests:** quote ID 1 must match in every property, including `CreatedAt` value and offset; `int.MaxValue` must return `null` from both. Both tests passed (reported).
- **Performance test:** 20 warm-up calls per handler, then 200 measured calls per handler, alternating EF Core and Dapper, each call timed with `Stopwatch`. The test passed (reported).

---

## 4A. SQL Comparison (Source Analysis)

The EF Core statement was captured from `Microsoft.EntityFrameworkCore.Database.Command` runtime logs. The Dapper statement is verified directly from its handler source; it was not captured at runtime.

**Dapper SQL (verified directly from source):**

```sql
SELECT Id, Author, Text, CreatedByUserId, CreatedAt
FROM Quotes
WHERE Id = @Id
```

**EF Core SQL (captured from runtime logs):**

```sql
SELECT TOP(1) [q].[Id], [q].[Author], [q].[Text], [q].[CreatedByUserId], [q].[CreatedAt]
FROM [Quotes] AS [q]
WHERE [q].[Id] = @query_Id
```

The actual parameter is `@query_Id` (DbType `Int32`).

- **Same columns and table:** both select the same five columns, in the same order, from `Quotes`.
- **Same parameterised filter:** both filter by ID through a parameter.
- **TOP(1):** `FirstOrDefaultAsync` asks the provider for at most one row, so the EF Core statement includes `TOP(1)`. The Dapper statement has no `TOP`; `QueryFirstOrDefaultAsync` reads only the first row it receives.
- **Why the results match:** `Id` is the primary key, so each statement matches at most one row. `TOP(1)` affects how many rows the server returns and may affect the plan. That has not been measured.
- **Other differences:** the EF Core statement's alias and bracketing are cosmetic. Its parameter is `@query_Id`; an earlier inferred name, `@__query_Id_0`, was wrong. Neither difference changes the result.

## 5. Results

| Build   | Handler | Total (ms) | Average per call (ms) |
| ------- | ------- | ---------- | --------------------- |
| Debug   | EF Core | 443.27     | 2.216                 |
| Debug   | Dapper  | 375.66     | 1.878                 |
| Release | EF Core | 709.96     | 3.550                 |
| Release | Dapper  | 576.62     | 2.883                 |

- **Release:** Dapper's total time was about 18.8% lower than EF Core's (576.62 ms against 709.96 ms).
- The builds are not compared with each other. This write-up makes no claim that Release is faster than Debug.
- **Limits:** one machine, one dataset of 500 rows, one quote. The logging and OpenTelemetry settings for these runs were not recorded, and Development settings add overhead. The numbers are local measurements, not conclusive production benchmarks.

---

## 6. Engineering Rule

1. **EF Core remains the default** for reads, writes, change tracking and migrations.
2. **Consider Dapper only when profiling identifies a genuine read-performance bottleneck** and benchmarking shows a meaningful improvement.
3. **Consider maintainability and SQL complexity before switching.** A hand-written query has to stay in step with the model, and Dapper does not see EF Core's change tracking, interceptors or OpenTelemetry instrumentation.
4. Before switching, confirm that the Dapper result matches the EF Core result on every supported provider, including `CreatedAt` value and offset.

---

## 7. Open Items

- **SQLite `DateTimeOffset` check (requirements 5 and 6):** not run. The comparison so far ran on SQL Server only.
- **Dapper SQL capture (requirement 3):** the EF Core SQL is captured from runtime logs. The Dapper SQL is verified from source only. A runtime capture would need the same logging setup.
- **Clean timing:** repeat the comparison with EF Core command logging and OpenTelemetry export turned off, and record the configuration used.

---

## Summary

### EF Core implementation

The existing EF Core handler uses LINQ to retrieve a quote by its ID and projects the result into `QuoteDetailsReadModel`.

```csharp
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
```

EF Core generates and executes the SQL automatically. `AsNoTracking()` avoids change-tracking overhead because this is a read-only operation.

### Dapper implementation

The Dapper handler executes a parameterised SQL query directly and maps the returned row into the same `QuoteDetailsReadModel`.

```csharp
var connection = db.Database.GetDbConnection();

var command = new CommandDefinition(
    Sql,
    new { Id = query.Id },
    cancellationToken: cancellationToken);

return await connection.QueryFirstOrDefaultAsync<QuoteDetailsReadModel>(command);
```

The SQL used by Dapper (verified from source) is:

```sql
SELECT Id, Author, Text, CreatedByUserId, CreatedAt
FROM Quotes
WHERE Id = @Id
```

Both implementations retrieve the same five columns and filter by quote ID. EF Core generates its SQL automatically, while Dapper gives the developer direct control over the SQL.

### Timing comparison

Both implementations ran against SQL Server with 500 records, using 20 warm-up calls followed by 200 measured calls each, on the same database and quote ID.

| Configuration | EF Core Total | Dapper Total | EF Core Average | Dapper Average |
| ------------- | ------------: | -----------: | --------------: | -------------: |
| Debug         |     443.27 ms |    375.66 ms |        2.216 ms |       1.878 ms |
| Release       |     709.96 ms |    576.62 ms |        3.550 ms |       2.883 ms |

**Result:** Dapper's total time was about 15.25% lower in the Debug run and about 18.8% lower in the Release run.

These are results from a local benchmark, not production performance guarantees. The benchmark used one machine, 500 records and repeated reads of the same quote.

### Rule: when to use Dapper vs EF Core

EF Core should remain the default for most data-access operations because it provides LINQ queries, change tracking, relationship management and easier maintainability. Dapper is a good alternative when profiling identifies a specific read-heavy or performance-critical query where EF Core introduces measurable overhead. Before switching to Dapper, compare both implementations using the same database, data and workload to confirm that the improvement is meaningful. Dapper gives greater control over SQL and can reduce ORM overhead, but developers must write and maintain that SQL by hand. Use EF Core for normal CRUD operations, and choose Dapper selectively for proven bottlenecks rather than replacing EF Core throughout the application.
