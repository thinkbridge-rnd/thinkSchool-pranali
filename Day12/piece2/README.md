# Day 12, Task 2: When to Reach for Dapper

This project is the Day 12 Task 2 work. It builds on Task 1 (Read Models and CQRS-lite with MediatR 12.5.0). Task 2 compares two ways of running the same single-quote read, Entity Framework Core and Dapper, and asks when a read query should stay on EF Core.

## Status

| Item                                                   | Status                                                                 |
| ------------------------------------------------------ | ---------------------------------------------------------------------- |
| Piece 2 folder created as a copy of Piece 1            | Done                                                                   |
| EF Core read implementation (baseline)                 | Done, unchanged                                                        |
| Dapper 2.1.100 package added                           | Done                                                                   |
| Dapper implementation of the same read                 | Done (not wired to any endpoint)                                       |
| Direct handler parity tests on `quotes_benchmark`      | Done: both tests passed (reported)                                     |
| EF Core vs Dapper performance test                     | Done: passed (reported); measured results in section 4                 |
| SQLite `DateTimeOffset` mapping check                  | Not done                                                               |
| SQL statement capture                                  | EF Core captured from runtime logs; Dapper verified from source only    |
| Engineering rule for choosing EF Core or Dapper        | Written (section 5); to be reviewed                                    |

## 1. Task Objective

Decide when a hand-written SQL query (Dapper) is worth using in an application that already uses EF Core. The choice should come from evidence: the same result from both approaches, and measured execution time under equivalent conditions.

## 2. The Two Implementations

Both handlers read one quote by `Id` and return the same `QuoteDetailsReadModel`, or `null` when no quote matches.

### 2.1 EF Core (baseline, unchanged)

`Application/Quotes/Queries/GetQuoteDetails/GetQuoteDetailsQueryHandler.cs`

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

- `AsNoTracking()`: the entities are not tracked, because a read does not change data.
- LINQ projection: `Select` builds `QuoteDetailsReadModel` directly, so only the five needed columns are read.
- `FirstOrDefaultAsync()`: returns the row, or `null` if none matches.

### 2.2 Dapper (new)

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

- Parameterised SQL: the `Id` value is passed as `@Id`, not built into the string.
- `QueryFirstOrDefaultAsync()`: returns the first row mapped to `QuoteDetailsReadModel`, or `null`.
- Shared connection: the connection comes from the `QuotesDbContext` (`db.Database.GetDbConnection()`), so both handlers use the same database and settings. The handler does not dispose it, because the DbContext owns it.
- The log message is the same as the EF Core handler: `Fetching quote with ID {QuoteId}`.

The Dapper handler is not called by any endpoint. `GET /api/quotes/{id}` still uses the EF Core handler.

## 3. How the Comparison Was Run

- **Database:** `quotes_benchmark` on SQL Server (`localhost,1433`), with 500 benchmark quote records. The connection string is read from the `QUOTES_BENCHMARK_CONNECTION` environment variable, so it is not stored in any file.
- **Test location:** `Quotes.Tests.Integration/BenchmarkReadParityTests.cs`. It builds one `SqlServerQuotesDbContext` and calls both handlers directly, without HTTP or MediatR. It does not add an endpoint.
- **Quote:** ID 1.
- **Timing:** each run used 20 warm-up calls per handler, then 200 measured calls per handler. The calls alternate EF Core and Dapper, one at a time, and each call is timed separately with `Stopwatch`.
- **Missing ID:** `int.MaxValue` returns `null` from both handlers (checked by the parity tests).

## 4. Results

These are local measurements from one machine, one dataset and one quote. They are not conclusive production benchmarks.

| Build   | Handler | Total (ms) | Average per call (ms) |
| ------- | ------- | ---------- | --------------------- |
| Debug   | EF Core | 443.27     | 2.216                 |
| Debug   | Dapper  | 375.66     | 1.878                 |
| Release | EF Core | 709.96     | 3.550                 |
| Release | Dapper  | 576.62     | 2.883                 |

- In the Release run, Dapper's total time was about **18.8% lower** than EF Core's (576.62 ms against 709.96 ms). Put another way, Dapper completed the same 200 calls in less time.
- The two builds are not compared with each other here. The Release figures are higher than the Debug figures in this data, and this write-up makes no claim about which build is faster.
- The run configuration for logging and OpenTelemetry was not recorded with these numbers. Development settings add overhead (see section 6), so the absolute values should not be read as clean measurements.

### 4.1 SQL Comparison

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

- **Same columns:** both select the same five columns, in the same order, from the same table (`Quotes`).
- **Same filter, parameterised:** both filter by ID through a parameter, not by building the value into the string.
- **The TOP(1) difference:** `FirstOrDefaultAsync` asks the provider for at most one row, so the EF Core statement includes `TOP(1)` on SQL Server. The Dapper statement has no `TOP`; `QueryFirstOrDefaultAsync` takes only the first row it receives.
- **Why the result is the same anyway:** `Id` is the primary key, so the `WHERE` clause matches at most one row in either statement. Both return the same quote. `TOP(1)` changes how many rows the server is asked to return and may affect the execution plan. That effect has not been measured.
- **Other differences:** the EF Core statement uses an alias and bracketed names. Its parameter is `@query_Id`. An earlier inferred name, `@__query_Id_0`, was wrong and is replaced by this captured one. Neither difference changes the result.

## 5. Engineering Rule

- **EF Core stays the default.** It handles reads, writes, change tracking and migrations, and keeps the entity model in one place.
- **Consider Dapper only when profiling identifies a genuine read-performance bottleneck and benchmarking shows a meaningful improvement.**
- **Consider maintainability and SQL complexity before switching.** Each hand-written query is SQL the team must keep in step with the model, and Dapper does not see EF Core's change tracking, interceptors or OpenTelemetry instrumentation.
- Before switching, confirm that the Dapper result matches the EF Core result on every supported provider, including the `CreatedAt` value and its offset.

## 6. Verification

| Check                                          | Result                              |
| ---------------------------------------------- | ----------------------------------- |
| Direct parity test, quote ID 1                 | Passed (reported)                   |
| Direct parity test, missing ID (`int.MaxValue`) | Passed (reported)                   |
| Performance comparison test                    | Passed (reported); results in section 4 |

These results were reported from local runs. Task 1 verification is listed in the Task 1 documentation and was not re-run for Task 2.

**Limitations of this evidence**

- The comparison ran on SQL Server only. The SQLite `DateTimeOffset` mapping has not been checked, so the mapping behaviour on SQLite is unknown.
- The Dapper SQL has not been captured at runtime. It is verified from source only.
- The Development configuration turns on EF Core command logging at Debug and sends OpenTelemetry to `localhost:4317`. Both add overhead. A clean measurement would turn them off.
- Only one quote and one dataset of 500 rows were measured.

## 7. Project Structure

```
Day12/piece2/
├── EXERCISE.md
├── README.md
├── QuotesApi/
│   ├── Application/Quotes/Queries/
│   │   ├── GetQuoteDetails/              (EF Core read: query, handler, read model)
│   │   └── GetQuoteDetailsDapper/        (Dapper read: query, handler)
│   ├── Extensions/QuoteEndpointExtensions.cs
│   ├── Models/Quote.cs
│   ├── Repositories/
│   ├── Data/QuotesDbContext.cs
│   └── Program.cs
└── Quotes.Tests.Integration/
    ├── BenchmarkReadParityTests.cs       (direct handler parity and performance tests)
    ├── QuotesCharacterizationTests.cs
    └── QuotesEndpointTests.cs
```

## 8. Known Limitations

- MediatR is pinned to version 12.5.0 (Apache 2.0). Versions 13 and later use a commercial licence.
- The Dapper handler is not used by any endpoint, so it is not tested through HTTP.
- `CreateQuoteRequest` contains DataAnnotations attributes that are not enforced. This predates Day 12.
- `QuotesApi/README.md` was copied from Day 7 and still describes the Day 7 project.
- The Task 1 README links to `evidence/api-build-success.png` and `evidence/integration-tests-passed.png`. The screenshots are stored in `Day12/evidances/` under different names, so the images will not display until the links or folder names are fixed.

## 9. Summary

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
| Debug         | 443.27 ms     | 375.66 ms    | 2.216 ms        | 1.878 ms       |
| Release       | 709.96 ms     | 576.62 ms    | 3.550 ms        | 2.883 ms       |

**Result:** Dapper's total time was about 15.25% lower in the Debug run and about 18.8% lower in the Release run.

These are results from a local benchmark, not production performance guarantees. The benchmark used one machine, 500 records and repeated reads of the same quote.

### Rule: when to use Dapper vs EF Core

EF Core should remain the default for most data-access operations because it provides LINQ queries, change tracking, relationship management and easier maintainability. Dapper is a good alternative when profiling identifies a specific read-heavy or performance-critical query where EF Core introduces measurable overhead. Before switching to Dapper, compare both implementations using the same database, data and workload to confirm that the improvement is meaningful. Dapper gives greater control over SQL and can reduce ORM overhead, but developers must write and maintain that SQL by hand. Use EF Core for normal CRUD operations, and choose Dapper selectively for proven bottlenecks rather than replacing EF Core throughout the application.
