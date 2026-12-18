# Day 11 – Task 1: Profile a deliberately slow endpoint

## Assignment

> Add a deliberately slow endpoint to your Week-1 API (e.g. an N+1 over authors→quotes plus a missing index).
> Profile it: capture p50/p99 under load (use bombardier or k6), the SQL it emits, and the execution plan.
> Exercise: Paste baseline p50/p99, offending SQL, and plan. State the two biggest problems found.

This document grows phase by phase. Sections for phases that are not done yet are listed under
[Status](#status) and are added when their results exist. Every result comes from an actual run;
numbers that are not measured yet are marked as **predictions**.

## Status

| # | Phase | Status |
|---|---|---|
| 1 | Copy the Week-1 API (`Day7/QuotesApi`) to `Day11/piece1/QuotesApi` | Done |
| 2 | Configuration: own user-secrets, SQL Server, `profiling` launch profile, database-name guard | Done |
| 3 | Seed data: 100 authors × 500 quotes | Done |
| 4 | Slow endpoint (N+1 over authors → quotes, no index on `Author`) | Done |
| 5 | Endpoint tests | Not started |
| 6 | SQL the endpoint emits | Done (captured in phase 4, see [Results](#results-2026-12-18)) |
| 7 | Execution plan and logical reads | Done |
| 8 | k6 load test: p50 / p99 | Done (p50 3.37 s, p99 5.16 s, see [Load test results](#results-2026-12-18-1)) |
| 9 | Results and the two biggest problems | Two biggest problems and p50 / p99 documented |

## Folder layout

```
Day11/piece1/
├── EXERCISE.md                     this document
├── QuotesApi/                      copy of Day7/QuotesApi, configured for Day 11
├── database/
│   ├── 01-seed-quotes.sql          inserts the 50,000 seed quotes (safe to rerun)
│   ├── 02-verify-seed.sql          read-only checks of the seed data
│   ├── 03-profile-queries.sql      read-only: table size, execution plans, logical reads, plan-cache statistics
│   └── 99-cleanup-seed-quotes.sql  removes only the seed quotes
└── load-tests/
    └── authors-with-quotes.js      k6 script: p50/p90/p95/p99 of /api/authors/slow?authorCount=50
```

## Environment

| Item | Value |
|---|---|
| SQL Server | SQL Server 2022 (16.0.4335.5) in the Docker container `day8-sqlserver`, `localhost,1433` |
| Database | `Day11ProfilingDb`, a separate database on that server; `Day8IndexingDb` and `Day9ConcurrencyDb` are not touched |
| API | `Day11/piece1/QuotesApi`, .NET 10, EF Core 10 with the SQL Server provider |
| Tools | SSMS for scripts, execution plans and logical reads; k6 (Docker image `grafana/k6`) for load |

### Configuration of the Day 11 API copy

| File | Setting |
|---|---|
| `QuotesApi.csproj` | Own `UserSecretsId` (`3f9c2b7e-…`), so Day 11 never reads or changes Day 7's secrets |
| `appsettings.json` | `Database:Provider = SqlServer`, `Database:RequiredName = Day11ProfilingDb`, empty `DefaultConnection` |
| user-secrets (not committed) | `ConnectionStrings:DefaultConnection`, `Jwt:SigningKey`, `Seed:Email`, `Seed:Password` |
| `Extensions/InfrastructureExtensions.cs` | Before migrating, the API stops if the connection string names any database other than `Day11ProfilingDb` |
| `appsettings.Profiling.json` + `profiling` launch profile | For load tests: EF SQL logging off, application information logs off (`QuotesApi: Warning`), no OpenTelemetry export |

Run modes. The two modes use **different ports on purpose**: k6 always targets 5184, so it can never
measure the Development instance (with SQL logging on) by mistake; if the Profiling instance is not
running, k6 fails with "connection refused" instead of producing wrong numbers.

| Purpose | Launch profile | Environment | URL | Command (from `Day11/piece1/QuotesApi`) |
|---|---|---|---|---|
| Capture SQL (EF command logging on) | `http` | Development | `http://localhost:5183` | `dotnet run --launch-profile http` |
| Load test (Release; SQL logging, app information logs and export off) | `profiling` | Profiling | `http://localhost:5184` | `dotnet run -c Release --launch-profile profiling` |

The startup line "Now listening on …" is not printed: `appsettings.json` sets the `Microsoft`
log level to `Warning`. A successful request is the proof that the API started.

The quote list endpoint needs both query parameters, for example
`http://localhost:5183/api/quotes?page=1&size=10`; without them it answers 400.

## Seed data

### Why a SQL script

The slow endpoint only shows its problems on a realistic amount of data. 50,000 quotes through
`POST /api/quotes` would need a token, take long and depend on timing; seeding inside the API would
change application code. One SQL script is fast, visible in SSMS and can be read line by line.

### What it creates

| Column | Value |
|---|---|
| `Author` | `Author 001` … `Author 100` |
| `Text` | `Quote 0001 by Author 001. Measure what matters, change one thing at a time, and measure again before trusting any improvement.` (126 characters) |
| `CreatedAt` | `2026-11-01T00:00:00+00:00` + ((q − 1) × 100 + (n − 1)) minutes, n = author number, q = quote number |
| `CreatedByUserId` | `day11-seed` (marks seed rows; the column has no foreign key, and no real user has this ID) |

100 authors × 500 quotes = **50,000 rows**. The script creates **no index**: `Author` stays
`nvarchar(max)` without an index, which is the missing index this task measures.

### Why the data is deterministic

- Every value is computed only from the author number and the quote number, so every run, on every
  machine, produces the same 50,000 rows.
- Every `CreatedAt` is different, so "the 3 latest quotes of an author" has exactly one answer.
- The expected rows are built first in a temporary table `#Expected` with `PRIMARY KEY (CreatedAt)`;
  a repeated time would fail immediately.
- The insert has no `ORDER BY`: the logical data set does not depend on insertion order.
- Only the `Id` values may differ (identity values continue from earlier inserts), so every check
  compares values, never `Id`.
- The block that builds `#Expected` is identical in all three scripts.

### Safety

| Rule | How |
|---|---|
| Only `Day11ProfilingDb` | Each script stops with an error if `DB_NAME()` is anything else. There is no `USE`: you choose the database, the script checks it. |
| Safe to rerun | First run inserts 50,000 rows; a later run checks the rows are exactly the expected data and inserts 0. Any other state stops with an error. |
| All or nothing | One transaction with `SET XACT_ABORT ON`; an error rolls everything back. |
| One run at a time | `sp_getapplock` on `Day11Seed` in the seed and cleanup scripts |
| Existing data kept | The seed script only inserts. `Users` and quotes created through the API are only counted. |
| Cleanup removes only seed rows | A row is deleted only if it has the marker **and** equals an expected row. It refuses if a collection still lists a seed quote, and rolls back if the number of other quotes or users changes. |

### How to run (SSMS)

1. Start the API once (`dotnet run --launch-profile http`) so the migrations create the tables, then stop it.
2. **File → Open → File…** → `Day11/piece1/database/01-seed-quotes.sql`.
3. In the toolbar's database box, choose **Day11ProfilingDb**.
4. Press **F5**. The **Results** tab shows one report row.
5. Press **F5** again: `InsertedThisRun` must be `0`.
6. Open `02-verify-seed.sql`, choose **Day11ProfilingDb**, press **F5**.

Expected results:

| Script / check | Expected |
|---|---|
| `01-seed-quotes.sql`, first run | `InsertedThisRun 50000`, `SeedQuotes 50000`, `SeedAuthors 100`, `OtherQuotes 0`, `TotalQuotes 50000`, `Users 1` |
| `01-seed-quotes.sql`, second run | `InsertedThisRun 0`, other columns unchanged |
| `02-verify-seed.sql` 1. Distribution | `Authors 100`, `MinQuotesPerAuthor 500`, `MaxQuotesPerAuthor 500` |
| 2. Content | `MissingRows 0`, `UnexpectedRows 0`, `DuplicateCreatedAt 0` |
| 3. Latest for Author 001 | `Quote 0500`, `Quote 0499`, `Quote 0498`, newest first |
| 4. Users / Other quotes | the seed user unchanged; `OtherQuotes 0` |
| 5. Indexes | only `PK_Quotes`, `CLUSTERED` |
| 6. `sp_spaceused` | `rows` 50,000; table size recorded for reading logical reads later |

To start again: run `99-cleanup-seed-quotes.sql` (expect `DeletedThisRun 50000`,
`RemainingMarkedQuotes 0`, `OtherQuotes` and `Users` unchanged), then `01-seed-quotes.sql`.

### Results (2026-12-18, SSMS on `localhost,1433`)

**Guard.** Run with `master` selected:

```
Msg 50001, Level 16, State 1, Line 23
Refusing to seed: the current database is not Day11ProfilingDb. Select it in the SSMS database box.
```

Nothing was changed.

**Seed runs** (`Day11ProfilingDb` selected):

| Run | InsertedThisRun | SeedQuotes | SeedAuthors | OtherQuotes | TotalQuotes | Users | ElapsedMs |
|---|---|---|---|---|---|---|---|
| 1st | 50000 | 50000 | 100 | 0 | 50000 | 1 | 987 |
| 2nd | 0 | 50000 | 100 | 0 | 50000 | 1 | 957 |

The second run inserted nothing: the script is safe to rerun. Most of its time is spent building
and comparing the 50,000 expected rows.

**Verification** (`02-verify-seed.sql`):

| Check | Result | Expected |
|---|---|---|
| 1. Distribution | 100 authors, min 500, max 500 quotes per author | ✔ |
| 2. Content | MissingRows 0, UnexpectedRows 0, DuplicateCreatedAt 0 | ✔ |
| 3. Latest for Author 001 | Quote 0500 (`2026-12-05 15:40 +00:00`, Id 45419), Quote 0499 (`14:00`, Id 46665), Quote 0498 (`12:20`, Id 46565) | ✔ |
| 4. Users / other quotes | 1 user (`you@example.com`, `quotes.write`), 0 other quotes | ✔ |
| 5. Indexes on `dbo.Quotes` | only `PK_Quotes`, `CLUSTERED` | ✔ |
| 6. `sp_spaceused dbo.Quotes` | rows 50,000; reserved 16,200 KB; data 16,000 KB; index_size 72 KB; unused 128 KB | recorded |

What these results show:

- The `Id` values in check 3 do not follow `CreatedAt` (45419, 46665, 46565). This is expected:
  the insert has no `ORDER BY`, so identity values say nothing about the data. Checks use
  `CreatedAt`, never `Id`.
- 16,000 KB of data is **about 2,000 pages of 8 KB**. A query that scans the whole table reads at
  least about that many pages. This is the reference number for the logical reads in a later phase.
- The only index is the clustered primary key on `Id`, so nothing can find an author's quotes
  without reading the whole table.

The cleanup script (`99-cleanup-seed-quotes.sql`) has not been run; it is only needed to start again.

## Slow endpoint

### Purpose

`GET /api/authors/slow?authorCount=N` returns the first N authors with their 3 latest quotes. It is
written badly **on purpose**, with the two problems this task asks to profile:

1. **N+1 queries:** one query for the list of authors, then one more query for every author.
2. **Missing index:** `Quotes.Author` has no index, so every one of those queries reads the whole table.

Do not copy this pattern into real endpoints. The fix is a later task; this task measures the slow version.

### Where it lives

| File | What |
|---|---|
| `QuotesApi/Extensions/ProfilingEndpointExtensions.cs` | The endpoint. It uses `QuotesDbContext` directly: no repository, no service. |
| `QuotesApi/DTOs/SlowAuthorsResponse.cs` | Response records `SlowAuthorsResponse`, `AuthorLatestQuotes`, `AuthorQuote` |
| `QuotesApi/Program.cs` | Maps it only when the environment is **Development** or **Profiling**. In Production (or any other environment) the route does not exist. |

Nothing else changed: no schema change, no migration, no index, same models, repositories and packages.
The endpoint needs no token (like `GET /api/quotes`); that is acceptable only because it is never mapped
in Production.

### Request and response

| `authorCount` | Result |
|---|---|
| 1 to 100 | **200** with the JSON below |
| 0, 101, −5 | **400** validation problem, `errors.authorCount = ["authorCount must be between 1 and 100."]` |
| missing, or not a number (`abc`) | **400** from ASP.NET Core parameter binding, before the endpoint code runs |

```json
{
  "requestedAuthors": 50,
  "authors": [
    {
      "author": "Author 001",
      "latestQuotes": [
        { "id": 45419, "text": "Quote 0500 by Author 001. Measure what matters, …", "createdAt": "2026-12-05T15:40:00+00:00" },
        { "id": 46665, "text": "Quote 0499 by Author 001. …", "createdAt": "2026-12-05T14:00:00+00:00" },
        { "id": 46565, "text": "Quote 0498 by Author 001. …", "createdAt": "2026-12-05T12:20:00+00:00" }
      ]
    }
  ]
}
```

The example values are the ones `02-verify-seed.sql` returned for `Author 001` on this database;
the `id` values differ on another database, the quotes and times do not.

### The query sequence (why it is N+1)

| Step | EF Core code | Runs per request |
|---|---|---|
| 1 | `db.Quotes.Select(q => q.Author).Distinct().OrderBy(a => a).Take(authorCount)` | 1 |
| 2 | inside `foreach (var author in authors)`: `db.Quotes.Where(q => q.Author == author).OrderByDescending(q => q.CreatedAt).ThenByDescending(q => q.Id).Take(3).Select(…)` | N (once per author) |

Every step is a separate database command: a separate network round trip to SQL Server and separate
work on the server. The loop awaits each query before starting the next one (a `DbContext` cannot run
two queries at the same time), so the waits add up.

| `authorCount` | Database commands per request |
|---|---|
| 1 | 2 |
| 50 | 51 |
| 100 | 101 |

The same data could come back in one or two round trips (for example one set-based query with
`ROW_NUMBER() OVER (PARTITION BY Author ORDER BY CreatedAt DESC, Id DESC)`).

### SQL we expect to capture

Approximate; the exact text EF Core 10 sends (including parameter names) is captured in the SQL
phase with the `http` profile.

```sql
-- step 1, once per request
SELECT TOP(@p) [q0].[Author]
FROM (SELECT DISTINCT [q].[Author] FROM [Quotes] AS [q]) AS [q0]
ORDER BY [q0].[Author];

-- step 2, once per author
SELECT TOP(@p) [q].[Id], [q].[Text], [q].[CreatedAt]
FROM [Quotes] AS [q]
WHERE [q].[Author] = @author
ORDER BY [q].[CreatedAt] DESC, [q].[Id] DESC;
```

### Logical reads: prediction (not measured yet)

> **Prediction only.** The real numbers will be measured in the execution-plan phase with
> `SET STATISTICS IO ON` and the actual execution plan in SSMS, and recorded in this document.

Starting point (measured in the seed phase): `dbo.Quotes` holds 16,000 KB of data, about
**2,000 pages** of 8 KB.

- Step 1 has no index on `Author` to read, so it must read every row to find the distinct authors:
  predicted about 2,000 pages.
- Step 2 cannot jump to one author's rows without an index; it must read all 50,000 rows to find the
  500 that match, then sort them to keep the top 3: predicted about 2,000 pages **each time**.

Predicted logical reads per request ≈ (1 + N) × 2,000 pages:

| `authorCount` | Queries | Predicted logical reads |
|---|---|---|
| 1 | 2 | ≈ 4,000 |
| 50 | 51 | ≈ 102,000 |
| 100 | 101 | ≈ 202,000 |

The measured numbers may differ: SQL Server can report extra worktable reads for the `DISTINCT` and
the sort, and the exact page count of the table is read later from `sys.dm_db_partition_stats`.

### Why the index cannot simply be added

`Author` is `nvarchar(max)`. SQL Server cannot use a `max` column as an index key (error 1919), and an
index key may be at most 1,700 bytes. Indexing `Author` would first need a schema change
(`HasMaxLength(…)` and a migration). For this task the index stays missing on purpose.

### How to call it

```powershell
# Development (SQL logging on): port 5183
curl.exe -i "http://localhost:5183/api/authors/slow?authorCount=1"
curl.exe -i "http://localhost:5183/api/authors/slow?authorCount=50"
curl.exe -i "http://localhost:5183/api/authors/slow?authorCount=0"

# Profiling (load test): port 5184
curl.exe -i "http://localhost:5184/api/authors/slow?authorCount=50"
```

### Manual checks

| Profile / port | Request | Expected |
|---|---|---|
| `http` / 5183 | `?authorCount=1` | 200; `Author 001` with Quote 0500, 0499, 0498; 2 `Executed DbCommand` lines in the console |
| `http` / 5183 | `?authorCount=50` | 200; `Author 001` … `Author 050`; 51 `Executed DbCommand` lines |
| `http` / 5183 | `?authorCount=100` | 200; 100 authors; 101 `Executed DbCommand` lines |
| `http` / 5183 | `?authorCount=0`, `101`, `-5` | 400 with `errors.authorCount` |
| `http` / 5183 | no parameter, `?authorCount=abc` | 400 from parameter binding |
| `profiling` / 5184 | `?authorCount=50` | 200; no SQL lines and no `Fetching quotes…` lines in the console |

### Results (2026-12-18)

| Check | Result |
|---|---|
| `dotnet build` | Succeeded, 0 errors. Only the 4 known package warnings (NU1902/NU1903), each listed twice (restore and build). |
| `http` / 5183, `?authorCount=50` | **200**. `requestedAuthors 50`; `Author 001` … `Author 050`, each with Quote 0500, 0499, 0498 (`Author 001`: ids 45419, 46665, 46565). |
| `profiling` / 5184, `?authorCount=50` (Release) | **200**, same data. The API console printed nothing after the build output: no SQL lines, no application information logs. |
| Database commands for one `?authorCount=50` request | **51**: 1 `DISTINCT` author query + 50 per-author queries, all under the request's trace ID `4e71e573…` |

How the 51 was counted: the `http` run was written to a log file. Before the request the log held
8 `Executed DbCommand` lines; after it, 59. The 8 come from startup (the migration check and the
seed-user lookup) and carry no request trace ID; the other **51** all carry the trace ID of the
`authorCount=50` request.

SQL captured from that log (EF Core 10, exact text):

```sql
-- once per request; parameter @p (Int32) = authorCount
SELECT TOP(@p) [q0].[Author]
FROM (
    SELECT DISTINCT [q].[Author]
    FROM [Quotes] AS [q]
) AS [q0]
ORDER BY [q0].[Author]

-- once per author; parameters @p (Int32) = 3, @author (nvarchar, Size = 4000)
SELECT TOP(@p) [q].[Id], [q].[Text], [q].[CreatedAt]
FROM [Quotes] AS [q]
WHERE [q].[Author] = @author
ORDER BY [q].[CreatedAt] DESC, [q].[Id] DESC
```

Parameter values are shown as `?` in the log because EF Core's sensitive-data logging is off.
`@author` is sent as a 4000-character parameter while the column is `nvarchar(max)`; there is no
index for it to miss.

Not run in this phase: `?authorCount=1` (expected 2 commands), `?authorCount=100` (expected 101
commands) and the 400 cases (`0`, `101`, `-5`, missing, `abc`). They are covered by the endpoint
tests in the next phase.

## Execution Plan and Logical Reads

### Purpose

The SQL log shows **how many** queries one request sends (51 for `authorCount=50`). The execution
plan shows **how SQL Server runs each one**, and the logical reads show **how much data each one
reads**. Together they show whether every query really reads the whole table because `Author` has
no index, and what one request costs inside SQL Server.

A **logical read** is one 8 KB page read from SQL Server's memory (buffer pool). It stays the same
whether the page was already in memory or first had to come from disk, which makes it a stable
measure of work. Physical reads (from disk) are reported separately.

### The script: `database/03-profile-queries.sql`

Read-only, with the same `DB_NAME()` guard as the other scripts at the start of every step. It never
clears the plan cache.

| Step | What it does |
|---|---|
| A | Exact size of `dbo.Quotes` from `sys.dm_db_partition_stats`: in-row data pages (what a full scan reads), in-row used pages, LOB pages, row-overflow pages |
| B | Query 1 of the API (distinct authors, `@p = 50`) through `sp_executesql`, with `SET STATISTICS IO ON` and `SET STATISTICS TIME ON` |
| C | Query 2 of the API (latest 3 quotes, `@p = 3`, `@author = N'Author 001'`) the same way |
| D | SQL Server's own counters for the API's two queries (`sys.dm_exec_query_stats`), to compare before and after one API request |

Steps B and C use `sp_executesql` with the parameter types EF Core sends (`@p int`,
`@author nvarchar(4000)`), so SQL Server plans them like the API's queries. Their text starts with the
comment `/* Day11 SSMS profiling */`: a comment does not change the plan, but it keeps these runs in
their own plan-cache entry, so Step D counts only the API's executions.

### How to run it in SSMS

1. Open `database/03-profile-queries.sql`; choose **Day11ProfilingDb** in the toolbar's database box.
2. Press **Ctrl+M** (Query → Include Actual Execution Plan). The toolbar button stays highlighted.
3. Press **F5**. Run it a **second time** and use the second run's times: the first run may read
   from disk. Logical reads are the same in both runs.

**Logical reads, CPU and elapsed time: Messages tab.** For each query, after the line
`===== Step B …` or `===== Step C …`:

```
Table 'Quotes'. Scan count 1, logical reads N, physical reads …, read-ahead reads …
 SQL Server Execution Times:
   CPU time = N ms,  elapsed time = N ms.
```

A line `Table 'Worktable'` (if present) is SQL Server's temporary work area for sorting or removing
duplicates; its reads are counted separately. `sp_executesql` prints more than one "Execution
Times" block: use the one directly after the `Table 'Quotes'` line.

**Operators: Execution plan tab.** One plan per statement; read the plans from right to left.
Hover over an operator, or select it and press **F4** for the Properties window:

| Property | Meaning |
|---|---|
| Operator name | e.g. *Clustered Index Scan* (reads the whole table) or *Clustered Index Seek* (jumps to the rows) |
| **Number of Rows Read** | rows SQL Server had to look at |
| **Actual Number of Rows** | rows that operator passed on |
| Estimated Number of Rows | what the optimizer expected; a big difference from the actual value is worth noting |
| Predicate | the filter applied while reading, e.g. `[Author] = @author` |

**Missing Index recommendation:** green text above a plan (`Missing Index (Impact …): CREATE
NONCLUSTERED INDEX …`). Its absence is a result too: SQL Server cannot use an `nvarchar(max)` column
as an index key.

**Step D: before and after one API request.**

1. Start the API with the `http` profile (port **5183**).
2. Select the Step D block and press **F5**. Note `ExecutionCount` and `TotalLogicalReads` for both
   rows ("before"). A row may show *Not in plan cache* if the API has not run that query yet; then
   send one request first and start again from step 2.
3. Send exactly one request:
   `curl.exe -s -o NUL -w "%{http_code}" "http://localhost:5183/api/authors/slow?authorCount=50"`
4. Run Step D again ("after") and subtract. Expected: Query 1 execution count **+1**, Query 2 **+50**.

### Prediction (before measuring)

From the seed phase: `dbo.Quotes` holds 16,000 KB of data, about 2,000 pages.

| | Query 1 | Query 2 |
|---|---|---|
| Main operator | Clustered Index Scan on `PK_Quotes`, then duplicate removal and Top | Clustered Index Scan on `PK_Quotes` with the `Author` predicate, then Top N Sort |
| Rows read / passed on by the scan | 50,000 / 50,000 | 50,000 / 500 |
| Logical reads | ≈ 2,000 (+ possible Worktable) | ≈ 2,000 |
| Missing Index recommendation | probably none | probably none (`nvarchar(max)` cannot be an index key) |

Predicted reads per request with `authorCount=50`: Query 1 + 50 × Query 2 ≈ **102,000**.

### Measured results

Run on 2026-12-18 in SSMS (`localhost,1433`, `Day11ProfilingDb`).

**Step A: `dbo.Quotes` size**

| Rows | In-row data pages | In-row used pages | Total reserved pages |
|---|---|---|---|
| 50,000 | 2,000 | 2,009 | 2,025 |

2,000 pages hold the rows themselves; the remaining 9 used pages are the upper levels of the
clustered index (`PK_Quotes`).

**Steps B and C: logical reads, time and execution plan**

| Measurement | Query 1 (distinct authors, `@p = 50`) | Query 2 (latest quotes, `@p = 3`, `Author 001`) |
|---|---|---|
| Exact page count (`dbo.Quotes`, Step A) | 2,009 in-row used pages | 2,009 in-row used pages |
| Logical reads | **2,009** | **2,009** |
| CPU time (this single execution) | 123 ms | 28 ms |
| Elapsed time (this single execution) | 121 ms | 26 ms |
| Main execution-plan operator | Clustered Index Scan (`PK_Quotes`) | Clustered Index Scan (`PK_Quotes`) |
| Rows read (scan) | 50,000 | 50,000 |
| Rows after the next step | 100 distinct authors (Hash Match Aggregate) | 500 rows of `Author 001` (Filter) |
| Actual rows returned | 50 | 3 |
| Plan, right to left | Clustered Index Scan → Hash Match (Aggregate) → Sort → Top | Clustered Index Scan → Filter → Sort → Top |
| Missing Index recommendation | not shown | not shown |

What this shows:

- **Both queries read the whole table.** 2,009 logical reads is every used page of `dbo.Quotes`;
  both scans read all 50,000 rows.
- **Query 2 reads 50,000 rows to return 3.** The scan passes all 50,000 rows on, a separate Filter
  keeps the 500 of `Author 001`, Sort orders them by `CreatedAt DESC, Id DESC`, Top keeps 3.
- **Query 1 reads 50,000 rows to return 50.** Hash Match reduces them to the 100 distinct authors,
  Sort orders them, Top keeps 50. It uses about 4× the CPU of Query 2 for the same pages.
- **No Missing Index recommendation** appears for either plan. SQL Server cannot use an
  `nvarchar(max)` column such as `Author` as an index key, so the usual hint is not offered even
  though the plan scans the whole table.
- The times are single SSMS executions: they compare the two queries; they are not the endpoint's
  latency, which is measured with k6.

**Per request (`authorCount=50`)**

| | Predicted | Measured |
|---|---|---|
| Logical reads, calculated: Query 1 + (50 × Query 2) | ≈ 102,000 | 2,009 + (50 × 2,009) = **102,459** |
| DMV execution-count delta, Query 1 | +1 | 9 → 10 = **+1** |
| DMV execution-count delta, Query 2 | +50 | 501 → 551 = **+50** |
| DMV logical-read delta, Query 1 | ≈ 2,000 | 18,081 → 20,090 = **+2,009** |
| DMV logical-read delta, Query 2 | ≈ 100,000 | 1,006,509 → 1,106,959 = **+100,450** (= 50 × 2,009) |
| DMV logical-read delta, Query 1 + Query 2 | ≈ 102,000 | **+102,459** |

The plan-cache counters (Step D, before and after exactly one API request) confirm the calculation
from the API's real execution: **one request = 51 queries = 51 full scans = 102,459 logical reads**
(≈ 800 MB of 8 KB pages read from memory) to return 150 quotes.

## The two biggest problems

### 1. N+1 database round trips

| Evidence | Value |
|---|---|
| Commands in the SQL log for one `authorCount=50` request | 51 (1 author query + 50 per-author queries) |
| Plan-cache execution-count delta for one request | Query 1 **+1**, Query 2 **+50** |

The endpoint asks the database for the authors once, then asks again **for every author**, one
query after the other. The number of queries grows with `authorCount` (2 for 1 author, 51 for 50,
101 for 100), and every query adds a network round trip, its own wait and its own work in SQL
Server. The same data could come back in one set-based query, for example with
`ROW_NUMBER() OVER (PARTITION BY Author ORDER BY CreatedAt DESC, Id DESC)`.

### 2. Full clustered index scans: `Author` has no usable index

| Evidence | Value |
|---|---|
| Plan of both queries | Clustered Index Scan of `PK_Quotes`, 50,000 rows read |
| Logical reads per query | 2,009 = every used page of the table |
| Query 2 | 50,000 rows read → 500 match → 3 returned |
| Missing Index recommendation | none (`Author` is `nvarchar(max)`) |

Because nothing is indexed by `Author`, SQL Server cannot go straight to one author's rows: every
query reads the entire table, so each query costs 2,009 pages however few rows it returns. Combined
with problem 1, the full scan is repeated 51 times per request: **102,459 logical reads**.
`Author` is `nvarchar(max)`, which cannot be an index key, so fixing this needs a schema change first
(a bounded length such as `HasMaxLength(…)`, then an index on `Author`, ideally including
`CreatedAt` and `Id`). The fix is a later task; this task measures the problem.

Latency under load for this endpoint is measured with k6 in the next section: p50 3.37 s, p99 5.16 s.

## Load test (k6)

### The script: `load-tests/authors-with-quotes.js`

| Item | Value |
|---|---|
| Target | `GET {BASE_URL}/api/authors/slow?authorCount=50`, default `BASE_URL` = `http://localhost:5184` (Profiling instance) |
| Stage 1, warm-up (not reported) | 1 virtual user for 30 s: warms the JIT, the connection pool and SQL Server's memory |
| Pause | 10 s, so the warm-up and the measurement never overlap |
| Stage 2, measurement | 5 virtual users for 2 min, no sleep: each sends the next request as soon as the previous one returns |
| Checks | HTTP 200 and `requestedAuthors === 50` |
| Thresholds | Correctness only: failure rate < 1 %, checks > 99 %. **No latency target**: this run records a baseline |
| Reported | p50 (`med`), p90, p95, p99, request count, failure rate, all for the measurement stage only (`{scenario:measure}`) |

5 virtual users is deliberately low: one request already runs 51 full scans (102,459 logical reads)
on a local SQL Server container that shares the machine with the API and k6.

### How to run (Docker)

1. Start the API in Release with the `profiling` profile (from `Day11/piece1/QuotesApi`):
   `dotnet run -c Release --launch-profile profiling`
2. Check it answers on 5184 (expected `200`):
   `curl.exe -s -o NUL -w "%{http_code}" "http://localhost:5184/api/authors/slow?authorCount=50"`
3. Run k6 in Docker from the repository root. Inside the container, `localhost` is the container
   itself, so `BASE_URL` points to the host:

```powershell
docker run --rm -i -e BASE_URL=http://host.docker.internal:5184 -v "${PWD}\Day11\piece1\load-tests:/scripts" grafana/k6 run /scripts/authors-with-quotes.js
```

### Results (2026-12-18)

Load: 1 virtual user for 30 s (warm-up), then 5 virtual users for 2 min (measured scenario), against
the Profiling instance on port 5184, `authorCount=50`.

| Metric | Measured scenario (5 VUs, 2 min) | Overall (warm-up + measured) |
|---|---|---|
| Requests | 175 | 198 |
| **p50** | **3.37 s** | 3.28 s |
| p90 | 4.22 s | 4.15 s |
| p95 | 4.62 s | 4.60 s |
| **p99** | **5.16 s** | 5.14 s |
| Average | 3.48 s | 3.23 s |
| Maximum | 5.23 s | 5.23 s |
| Throughput | 1.078099 requests/s | 1.219792 requests/s |
| Failed requests | 0 / 175 (0 %) | 0 / 198 (0 %) |

The **measured scenario** is the baseline: **p50 = 3.37 s, p99 = 5.16 s**. The overall column also
contains the 23 warm-up requests sent by a single user, so it is shown only for completeness.

**Correctness**

| Check | Result |
|---|---|
| HTTP status is 200 | passed |
| `requestedAuthors` is 50 | passed |
| All checks (whole run) | 396 / 396 passed (100 %) |

### Interpretation

- **Correct under load.** Every request (198 of 198) returned 200 with the requested 50 authors; no
  request failed.
- **Slow under load.** With only 5 concurrent users, half of the requests took longer than 3.37 s
  and the slowest 1 % took up to 5.16 s (p99). The API served about 1.08 requests per second.
- This matches the database findings above: each request runs 51 queries (N+1), and each query
  scans the whole table (2,009 logical reads), **102,459 logical reads per request**. Five users
  sending requests back to back keep SQL Server busy scanning the same 50,000 rows again and again.
- These numbers come from one local run (API, SQL Server container and k6 on the same machine).
  They are a baseline to compare a fix against, not a statement about production capacity.
