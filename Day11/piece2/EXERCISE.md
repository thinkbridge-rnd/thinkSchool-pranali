# Day 11 – Piece 2: Make the slow endpoint faster

Status: **complete**. The target was reached in the measured run: p99 **77.39 ms** against a target of **≤ 516 ms**. All results below are from one run of each measurement, on one local machine. Step D (plan-cache matching) was validated against a real API request on 19 December 2026 (section 7).

## 1. Goal and result

Reduce the p99 latency of `GET /api/authors/slow?authorCount=50` by at least 10× compared with Piece 1.

| Version | Measured scenario p50 | Measured scenario p99 | SQL commands per request | Logical reads per request |
|---|---|---|---|---|
| Piece 1: original (N+1 loop) | 3.37 s | 5.16 s | 51 | 102,459 (measured as a plan-cache delta, Piece 1 Step D) |
| Piece 2, step 1: one LINQ statement | 1.12 s | 1.58 s | 1 | 103,444 (SSMS) |
| **Piece 2, final: OUTER APPLY** | **25.96 ms** | **77.39 ms** | **1** | **1,324 (SSMS)** |

### p99 comparison (measured scenario)

| Measure | Value |
|---|---|
| Piece 1 baseline p99 | 5.16 s (5,160 ms) |
| Piece 2 final p99 | 77.39 ms |
| Absolute reduction | 5,082.61 ms |
| Percentage reduction | 98.5% (5,082.61 ÷ 5,160) |
| Improvement factor | about 66.7× (5,160 ÷ 77.39) |
| Target: at least 10× (p99 ≤ 516 ms) | **Achieved** |

- **Step 1 (LINQ) → final:** p99 1.58 s → 77.39 ms, a 95.1% reduction (about 20×). Step 1 did **not** reach the target: 1.58 s is about 3× the target.
- The factor depends on Piece 1's p99 of 5.16 s. That value is recorded to 10 ms, so the factor is good to about ±0.1.

**Limitations of this comparison**
- **Not configuration-matched.** Piece 1 was measured in **Release** (`dotnet run -c Release --launch-profile profiling`). Piece 2 was measured in the default **Debug** configuration (no `-c Release`). Debug builds are usually slower than Release builds, but this was not measured here. A Release run of Piece 2 would be needed for a matched comparison.
- **Local runs.** Both were run on one local machine, with the API, the SQL Server container and k6 on the same host. The results show the improvement for this workload. They are not production performance.
- **One run of each measurement**, as recorded. Neither was repeated.

The Piece 1 baseline is in [`../piece1/EXERCISE.md`](../piece1/EXERCISE.md). Piece 1 was not changed. Piece 1 and Piece 2 use separate database configurations (database `Day11ProfilingDb` and `Day11OptimizationDb`, separate user-secrets IDs, and ports 5183–5184 and 5185–5186), so both APIs can run at the same time.

## 2. Original problem and bottlenecks (Piece 1)

- **Problem 1: N+1 round trips.** The endpoint asked for the authors, then sent one more query per author. With `authorCount=50` that is 51 SQL commands per request.
- **Problem 2: full scans.** `Quotes.Author` was `nvarchar(max)` with no index. SQL Server cannot index an `nvarchar(max)` column, so each query read all 2,009 pages of the table, even when it returned 3 rows. One request read 102,459 pages.

### Changes by type

| Type | Change | Where |
|---|---|---|
| Application code | Replaced the N+1 loop (51 SQL commands per request) with one parameterized statement sent through `Database.SqlQuery<T>`. Grouping in C#. Response shape unchanged. Validation of `authorCount` (1–100) before the query runs. | `QuotesApi/Extensions/ProfilingEndpointExtensions.cs` |
| Database schema and index | `Quotes.Author` changed from `nvarchar(max)` to `nvarchar(100)`. New nonclustered index `IX_Quotes_Author_CreatedAt_Id`. | `QuotesApi/Migrations/SqlServer/20261218134644_BoundAuthorAndIndexAuthorQuotes.cs`, `QuotesApi/Data/SqlServerQuotesDbContext.cs` |
| Profiling and documentation | `profiling` launch profile on port 5186; seed, verify and profile SQL scripts; k6 script on port 5186; this document. | `QuotesApi/Properties/launchSettings.json`, `database/`, `load-tests/`, `EXERCISE.md` |

Piece 1 was not changed.

## 3. Intermediate optimisation: one LINQ statement, and its limit

The first Piece 2 change replaced the loop with a single LINQ query. EF Core sent **one** SQL statement, which removed Problem 1. It used a `LEFT JOIN` to a subquery that ranks every quote with `ROW_NUMBER() OVER (PARTITION BY Author ORDER BY CreatedAt DESC, Id DESC)` and keeps rows where `rn <= 3`.

This version did **not** solve Problem 2:
- SQL Server had to rank every quote of every author before it could keep the top 3, so the ranking could not seek to one author's rows.
- The plan showed the ranking side running once per author, so the index was scanned again for each author (our reading; the LINQ plan was not saved in the repository, so this is not checked against a file). Logical reads stayed at 103,444, about the same as Piece 1.
- Measured p99 was 1.58 s. The single round trip helped, but the reads were still too high.

## 4. Why OUTER APPLY

The fix is to ask for each author's latest three quotes in a **correlated** lookup:

- `OUTER APPLY (SELECT TOP (3) … WHERE Author = a.Author ORDER BY CreatedAt DESC, Id DESC)` is run once per author.
- Each lookup can use an **Index Seek** on `IX_Quotes_Author_CreatedAt_Id`, reading only that author's rows, and stops after 3.
- `OUTER APPLY` (rather than `CROSS APPLY`) keeps an author even if it had no quotes, so the author list is never silently shortened.

Why raw SQL: EF Core produced the `ROW_NUMBER()` form from the LINQ. Our reading is that its outer side, a list of distinct author names, gave EF no table row to correlate with. Writing the statement explicitly is the simplest way to get the `OUTER APPLY` shape. The LINQ query was removed.

## 5. Final SQL approach

The endpoint sends one parameterized statement through EF Core's `Database.SqlQuery<T>` with an interpolated `FormattableString`. The values are sent as SQL parameters, not pasted into the text.

From [`QuotesApi/Extensions/ProfilingEndpointExtensions.cs`](QuotesApi/Extensions/ProfilingEndpointExtensions.cs):

```csharp
FormattableString sql = $"""
    SELECT a.[Author] AS [Author], q.[Id] AS [Id], q.[Text] AS [Text], q.[CreatedAt] AS [CreatedAt]
    FROM (SELECT DISTINCT TOP ({authorCount}) [Author] FROM [Quotes] ORDER BY [Author]) AS a
    OUTER APPLY (
        SELECT TOP ({QuotesPerAuthor}) [Id], [Text], [CreatedAt]
        FROM [Quotes]
        WHERE [Author] = a.[Author]
        ORDER BY [CreatedAt] DESC, [Id] DESC
    ) AS q
    ORDER BY a.[Author], q.[CreatedAt] DESC, q.[Id] DESC
    """;

var rows = await db.Database
    .SqlQuery<AuthorQuoteRow>(sql)
    .ToListAsync(cancellationToken);
```

- `{authorCount}` (1–100, checked before the query runs) becomes parameter `@p0`.
- `{QuotesPerAuthor}` (3) becomes parameter `@p1`.
- The intermediate type is `AuthorQuoteRow(string Author, int? Id, string? Text, DateTimeOffset? CreatedAt)`. The three quote fields are nullable because `OUTER APPLY` returns a row with NULLs for an author that has no quotes.

**Ordering.** The outer `ORDER BY a.[Author]` gives a fixed author order. The inner `ORDER BY CreatedAt DESC, Id DESC` gives each author's quotes newest first, with `Id` breaking ties. `Id` is the primary key, so the order is deterministic.

**Response grouping (C#).** Because the SQL sorts by author, all rows of one author are next to each other. A simple loop starts a new `AuthorLatestQuotes` when the author name changes and adds only rows with a non-null `Id`, `Text` and `CreatedAt`. The result is the same `SlowAuthorsResponse` → `AuthorLatestQuotes` → `AuthorQuote` structure as Piece 1.

**Note on the exact text.** The SQL above is the statement in the code. The exact text EF Core sends was not captured in these docs. Step D (section 7) confirmed that the text SQL Server cached for the API contains both distinctive fragments used for matching: `FROM (SELECT DISTINCT TOP (@p0) [Author] FROM [Quotes] ORDER BY [Author]) AS a` and `SELECT TOP (@p1) [Id], [Text], [CreatedAt]`.

## 6. Composite index

| Item | Value |
|---|---|
| Name | `IX_Quotes_Author_CreatedAt_Id` |
| Key columns | `Author ASC`, `CreatedAt DESC`, `Id DESC` |
| Included column | `Text` |
| Created by | the migration `BoundAuthorAndIndexAuthorQuotes` (generated by EF, in `QuotesApi/Migrations/SqlServer/`) |
| Verified | The name and the `NONCLUSTERED` type are visible in the verify screenshot. That screenshot predates the update to check 5, so the key columns and `INCLUDE (Text)` are not confirmed by saved evidence. The final plan's Index Seek uses this index. |

![Verify seeding output: PK_Quotes and IX_Quotes_Author_CreatedAt_Id on dbo.Quotes](evidences/02-verify-seeding.png)

Why this index:
- **`Author` first:** each lookup filters on one author, which is the first step of the seek.
- **`CreatedAt DESC, Id DESC`:** the rows come out already in the order the query asks for, so SQL Server does not need a sort.
- **`INCLUDE (Text)`:** the index holds every column the query returns, so SQL Server does not visit the table (a covering index).
- **Key size:** `nvarchar(100)` (200 bytes) + `datetimeoffset` (10 bytes) + `int` (4 bytes) is well below SQL Server's 1,700-byte limit for nonclustered indexes.
- **Column bound:** `Quotes.Author` changed from `nvarchar(max)` to `nvarchar(100)`. The API already rejects longer authors (`CreateQuoteRequest` has `[StringLength(100)]`), and the seed authors are at most 10 characters. The change is in the migration file; no screenshot shows the column type.

**Why 150 rows.** The outer `SELECT DISTINCT TOP (50)` returns 50 authors. Each author's `OUTER APPLY` returns its latest `TOP (3)` quotes. Every seed author has 500 quotes, so each returns exactly 3: 50 × 3 = 150. The plan shows 150 rows out of the Nested Loops. An author with fewer than 3 quotes would return fewer rows, and an author with none returns one NULL row, which the C# code skips.

## 7. Execution plan and logical reads

Measured in SSMS with **Include Actual Execution Plan** on, `SET STATISTICS IO ON` and `SET STATISTICS TIME ON`, running the final query above.

| Measurement | Previous (LINQ, LEFT JOIN + ROW_NUMBER) | Final (OUTER APPLY) |
|---|---|---|
| Rows returned | not recorded | 150 |
| Logical reads | 103,444 | **1,324** (about 98.7% fewer) |
| Physical reads | not recorded | 0 |
| Scan count | not recorded | 51 |
| CPU time | 3,127 ms | **31 ms** |
| Elapsed time | 391 ms | **33 ms** |

**Before (Piece 1, N+1), as recorded in [`../piece1/EXERCISE.md`](../piece1/EXERCISE.md).** Both queries were measured in SSMS on 2026-12-18. No screenshot of that plan is in the repository.

| Piece 1 query | Plan, right to left | Rows read | Logical reads |
|---|---|---|---|
| Query 1: distinct authors (once per request) | Clustered Index Scan (`PK_Quotes`) → Hash Match (Aggregate) → Sort → Top | 50,000 | 2,009 |
| Query 2: latest quotes (once per author) | Clustered Index Scan (`PK_Quotes`) → Filter → Sort → Top | 50,000 | 2,009 |

Both plans read the whole table. Query 2 reads 50,000 rows to return 3. Neither plan had a Missing Index recommendation.

**After (final, Piece 2), screenshot `evidences/execution-plan.png`.** The plan shows actual row counts, and the query returned 150 rows.

![Final OUTER APPLY execution plan (SSMS)](evidences/execution-plan.png)

Read right to left:
- **NonClustered Index Scan** on `IX_Quotes_Author_CreatedAt_…` (the name is cut off in the screenshot). It read **25,001 rows** and carries 96% of the estimated cost. It reads the nonclustered index, not the clustered table, because the index includes `Text`.
- **Stream Aggregate** → **Top** keeps **50** authors (50 of 50).
- **Nested Loops (Left Outer Join)** returns **150** rows (150 of 150).
- Inner side: a **Compute Scalar** and a **NonClustered Index Seek** on the same index (150 rows in total), then a **Top** that keeps 3 quotes per author (150 of 150).

**Why the outer scan reads 25,001 rows, not 50,000.** Stream Aggregate needs the authors in order, and the index is sorted by `Author`, so the scan can stop once it has seen 50 distinct authors. Each author has 500 quotes, so that is 50 × 500 = 25,000 rows, plus one row to see that the next author has started. This is derived from the plan counts and the seed data; it is not a separate measurement. An earlier version of this section said the scan must see every row. The plan shows it does not.

**Why an index scan is not automatically a problem.** A scan is a problem when it reads far more rows than the query needs, and repeats for every author. Here the scan happens once, reads a narrow index in order, and stops early. The expensive pattern in Piece 1 was a full table scan repeated 51 times per request.

**Why the inner seek matters.** Each of the 50 lookups seeks straight to one author's rows, reads the first 3 in `CreatedAt DESC, Id DESC` order, and stops. The full-table scan per author is what produced the 102,459 logical reads in Piece 1.

**Scan count 51** means SQL Server accessed the index 51 times: one scan for the distinct author list, and one seek per author (50). It does **not** mean 51 full-table scans. The reads confirm it: 1,324 pages in total, against about 2,009 pages for one full table read.

### Plan-cache validation (Step D), 19 December 2026

Step D was run before and after one real API request, `GET http://localhost:5185/api/authors/slow?authorCount=50`, which returned **HTTP 200**.

| Step D column | BEFORE | AFTER | Difference |
|---|---|---|---|
| Status | Found | Found | — |
| ExecutionCount | 23,786 | 23,787 | **+1** |
| TotalLogicalReads | 31,008,238 | 31,009,541 | **+1,303** |
| LastExecutionLogicalReads | 1,303 | 1,303 | — |
| CacheEntries | 1 | 1 | unchanged |

What this shows:
- The two-fragment match (`FROM (SELECT DISTINCT TOP (@p0) …` and `SELECT TOP (@p1) …`) found the API's query in the plan cache. The status is Found, not "Not in plan cache", and the count rose by one execution.
- The request added one execution and 1,303 logical reads, which equals `LastExecutionLogicalReads` for that execution. Before the request, the average was 31,008,238 ÷ 23,786 ≈ 1,303.6 reads per execution, so each execution reads about the same amount.
- `CacheEntries` stayed at 1, so the plan was not recompiled between the two readings.

**Difference from the SSMS figure.** Step D reports 1,303 logical reads for one API execution. The SSMS run in the table above reports 1,324. That run uses `DECLARE`d parameters and SSMS session settings. Both describe the same query shape. The 21-read difference is not explained by anything in the repository and is not reconciled here.

**Limitations of this measurement**
- The counts are cumulative since the plan was cached. Only the difference between two readings means anything.
- Plan eviction, recompilation, a restart or `DBCC FREEPROCCACHE` resets or splits the counts. None is recorded between the two readings here, but the server's history was not checked.
- Other clients running the same SQL would add to the counts, so the readings assume that no other execution happened between them. The before count (23,786) is close to the 23,785 requests in the k6 run, but this document does not show what else ran, so the origin of that count is not verified.
- Step D is a check for this assignment. It is not a general monitoring system.

## 8. Load test results (k6)

Same workload as Piece 1: 1 virtual user for 30 s (warm-up), then 5 virtual users for 2 min (measured scenario), `authorCount=50`, the same checks and thresholds. Piece 2 was run against port 5186.

**Final OUTER APPLY version, measured scenario (`scenario:measure`)**

| Metric | Value |
|---|---|
| Requests | 21,442 |
| Median (p50) | **25.96 ms** |
| Average | 27.52 ms |
| p90 | 33 ms |
| p95 | 37.53 ms |
| **p99** | **77.39 ms** |
| Maximum | 152.23 ms |
| Failed requests | 0% |

**Whole run (warm-up included), for completeness**

| Metric | Value |
|---|---|
| Requests | 23,785 |
| Checks | 47,570 (100% passed) |
| Failed requests | 0% |
| p99 | 75.66 ms |

The whole-run p99 is slightly lower than the measured-scenario p99. The warm-up requests come from a single user with no competition for the server, so they are faster. Use the measured scenario for comparisons.

Screenshots of the final run's output:
- ![k6 total results, final version](evidences/k9%20result.png) (`k9 result.png`): the TOTAL RESULTS block. Its `{ scenario:measure }` lines match the table above. The top of the image also shows an unlabelled `checks_total 1376` block, which this document does not explain.
- ![k6 end of run, stages and execution](evidences/k9_result-2.png) (`k9_result-2.png`): the end of the run, with the `warmup` stage (1 VU, 30 s) and the `measure` stage (5 VUs, 2 m 0 s).

**Intermediate LINQ version, measured scenario**

| Metric | Value |
|---|---|
| Requests | 537 |
| Median (p50) | 1.12 s |
| Average | 1.12 s |
| p90 | 1.29 s |
| p95 | 1.35 s |
| **p99** | **1.58 s** |
| Maximum | 1.75 s |
| Failed requests | 0% |

**Before and after (measured scenario)**

| Metric | Piece 1 (N+1) | Step 1 (LINQ) | Final (OUTER APPLY) |
|---|---|---|---|
| p50 | 3.37 s | 1.12 s | **25.96 ms** |
| p90 | 4.22 s | 1.29 s | 33 ms |
| p95 | 4.62 s | 1.35 s | 37.53 ms |
| p99 | 5.16 s | 1.58 s | **77.39 ms** |
| Requests in 2 min | 175 | 537 | 21,442 |
| Failed requests | 0 | 0 | 0 |
| Target p99 ≤ 516 ms | no | no | **yes** |

Neither Piece 2 run had failed requests. The final run had 100% of checks passed (status 200 and `requestedAuthors` 50). The checks result for the intermediate LINQ run was not recorded.

## 9. Conclusion

- **Problem 1 (N+1) is solved.** One SQL statement per request replaces 51.
- **Problem 2 (full scans) is solved** for the per-author lookups. The `nvarchar(100)` bound and the composite index let each lookup seek. The distinct author list still scans the index once, which is expected.
- **Target reached.** The measured p99 is 77.39 ms, against a target of 516 ms.
- Both steps were needed. The single statement alone (step 1) cut p99 to 1.58 s but did not reach the target. OUTER APPLY with index seeks reduced it to 77.39 ms.

These are measurements from one run on one local machine (API, SQL Server container and k6 on the same host). They show the improvement for this workload. They do not show production capacity.

---

## 10. Complete execution guide

Follow the sections in order. Passwords and keys are never written in this document; you set them yourself in user-secrets.

### A. Prerequisites

| Tool | Used for |
|---|---|
| .NET 10 SDK | building and running the API (`dotnet build`, `dotnet run`, `dotnet user-secrets`) |
| Docker Desktop | running the SQL Server container (`day8-sqlserver`, shared with Piece 1) and the k6 container |
| SQL Server container `day8-sqlserver` | the database server, on `localhost,1433` |
| SQL Server Management Studio (SSMS) | running the seed, verify and profiling SQL, and viewing execution plans |
| PowerShell | every command in this guide |
| Git repository checkout | the repository root `D:\thinkSchool\thinkSchool-pranaliWalekar` |

### B. Database preparation

1. **Check the SQL Server container.** In PowerShell:
   ```powershell
   docker ps --filter "name=day8-sqlserver"
   ```
   If it is not listed, start it: `docker start day8-sqlserver`.

2. **Connect with SSMS.** Server name `localhost,1433`, login `sa`, with the password you use for that container.

3. **The database is created for you.** `Day11OptimizationDb` does not need a manual `CREATE DATABASE`. The API creates it on its first start (step 5), because `Program.cs` calls `ApplyMigrationsAsync` at startup, which calls `Database.MigrateAsync`.

4. **Set the User Secrets (once).** From `Day11\piece2\QuotesApi`, set these four keys. Replace the placeholders with your own values; never commit them.
   ```powershell
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=Day11OptimizationDb;User Id=sa;Password=<your password>;TrustServerCertificate=True;Application Name=QuotesApi-Day11-Opt"
   dotnet user-secrets set "Jwt:SigningKey" "<a random key of at least 32 bytes>"
   dotnet user-secrets set "Seed:Email" "<email of the seed user>"
   dotnet user-secrets set "Seed:Password" "<password of the seed user>"
   ```
   - `DefaultConnection` must name `Day11OptimizationDb`.
   - `Jwt:SigningKey` must be at least 32 bytes. Generate a random one, for example with `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))`, and do not reuse one from another piece.
   - `Seed:Email` and `Seed:Password` create the first user at startup (`SeedUserAsync`).
   - The UserSecretsId `a71c9e42-6d35-4b80-9f21-c8e7d4a53016` keeps these separate from Piece 1 and Day 7.
   - Check the key names only, with `dotnet user-secrets list`. Do not paste the values anywhere.

5. **Migrations are applied by the API.** The startup code runs `ApplyMigrationsAsync` before the app serves requests. It first checks that the connection string names the database in `Database:RequiredName` (set to `Day11OptimizationDb` in `appsettings.json`), then calls `MigrateAsync`. Starting the API (section C) is the migration step. You do not need `dotnet ef database update`, and it would bypass that check.
   - The migration that adds the bounded `Author` column and the composite index is `Migrations/SqlServer/20261218134644_BoundAuthorAndIndexAuthorQuotes.cs`.
   - Its `Up` method alters `Author` to `nvarchar(100)` and creates `IX_Quotes_Author_CreatedAt_Id` with `Text` included.

6. **Seed the data (SSMS).**
   1. Open `database/01-seed-quotes.sql`. In the toolbar's database box, choose **Day11OptimizationDb**. Press **F5**.
   2. Press **F5** again. The second run inserts nothing, which proves it is safe to repeat.
   3. Open `database/02-verify-seed.sql`, choose **Day11OptimizationDb**, press **F5**.

   ![Seed run result, first run: 50,000 rows inserted](evidences/01-seed-data.png)

   This screenshot was taken before the `01-seed-quotes.sql` header was corrected, so its comment still shows the old text.

7. **What successful verification shows** (`02-verify-seed.sql`):

   | Check | Expected |
   |---|---|
   | 1. Distribution | 100 authors; 500 quotes each (min 500, max 500) |
   | 2. Content | 0 missing rows; 0 unexpected rows; 0 duplicate `CreatedAt` |
   | 3. Latest for `Author 001` | `Quote 0500`, `Quote 0499`, `Quote 0498`, newest first |
   | 4. Users and other quotes | 1 user (the seed user); 0 quotes created outside the seed |
   | 5. Indexes on `dbo.Quotes` | Two rows, both `Verdict = OK`: `PK_Quotes` (clustered, key `Id ASC`) and `IX_Quotes_Author_CreatedAt_Id` (nonclustered, key `Author ASC, CreatedAt DESC, Id DESC`, included `Text`). Any missing, extra or different index is reported as `MISSING`, `UNEXPECTED` or `DEFINITION DIFFERS`, and the script then stops with error 50005 |
   | 6. Table size | recorded for reference |

   The first run of `01-seed-quotes.sql` reports 50,000 rows inserted. The second run reports 0.

### C. Build and run the API

Open PowerShell and run:

```powershell
cd D:\thinkSchool\thinkSchool-pranaliWalekar\Day11\piece2\QuotesApi
dotnet build
dotnet run --launch-profile profiling
```

- **`--launch-profile profiling`** uses the `profiling` profile in `Properties/launchSettings.json`, the exact key in that file. It listens on **port 5186** and sets the environment to `Profiling`.
- **Configuration: Debug.** No `-c` option was given, so the recorded Piece 2 measurements were collected in the default **Debug** configuration, not Release. Do not describe them as Release results.
- In the Profiling environment, SQL command logging and the application's own information logs are off, so the console shows little output. That is intended.
- Leave this window running. Stop the API with **Ctrl+C**.

**Verify the endpoint.** In a **second** PowerShell window:

```powershell
Invoke-WebRequest "http://localhost:5186/api/authors/slow?authorCount=50" -UseBasicParsing
```

Expected:
- `StatusCode` is **200**.
- The `Content` JSON has `"requestedAuthors": 50` and 50 entries in `authors`.
- Each author has a `latestQuotes` list of 3 quotes, newest first.

Example shape (the `id` values depend on your database):

```json
{
  "requestedAuthors": 50,
  "authors": [
    {
      "author": "Author 001",
      "latestQuotes": [
        { "id": 45419, "text": "Quote 0500 by Author 001. …", "createdAt": "2026-12-05T15:40:00+00:00" },
        { "id": 46665, "text": "Quote 0499 by Author 001. …", "createdAt": "2026-12-05T14:00:00+00:00" },
        { "id": 46565, "text": "Quote 0498 by Author 001. …", "createdAt": "2026-12-05T12:20:00+00:00" }
      ]
    }
  ]
}
```

**Invalid `authorCount` values.** The endpoint checks 1–100:

```powershell
curl.exe -i "http://localhost:5186/api/authors/slow?authorCount=0"
curl.exe -i "http://localhost:5186/api/authors/slow?authorCount=101"
curl.exe -i "http://localhost:5186/api/authors/slow?authorCount=-5"
```

Expected: **400** with a validation problem whose `errors.authorCount` is `"authorCount must be between 1 and 100."`.

A missing value or a non-number (`abc`) is rejected by ASP.NET Core before the endpoint runs, also with **400**. PowerShell's `Invoke-WebRequest` reports any 4xx as an error, so use `curl.exe -i` to see the status and body.

### D. SQL execution plan and performance measurement (SSMS)

1. Open a **new query window** in SSMS. In the toolbar's database box, choose **Day11OptimizationDb**.
2. Press **Ctrl+M** (Include Actual Execution Plan). The button stays highlighted while it is on.
3. Run these two lines first, then the query:
   ```sql
   SET STATISTICS IO ON;
   SET STATISTICS TIME ON;
   ```
4. Paste and run the query below. `DECLARE` gives the two parameters the values the API uses.
   ```sql
   DECLARE @p0 int = 50;  -- authorCount
   DECLARE @p1 int = 3;   -- QuotesPerAuthor

   SELECT a.[Author] AS [Author], q.[Id] AS [Id], q.[Text] AS [Text], q.[CreatedAt] AS [CreatedAt]
   FROM (SELECT DISTINCT TOP (@p0) [Author] FROM [Quotes] ORDER BY [Author]) AS a
   OUTER APPLY (
       SELECT TOP (@p1) [Id], [Text], [CreatedAt]
       FROM [Quotes]
       WHERE [Author] = a.[Author]
       ORDER BY [CreatedAt] DESC, [Id] DESC
   ) AS q
   ORDER BY a.[Author], q.[CreatedAt] DESC, q.[Id] DESC;
   ```
   Because the values are declared in SSMS, the plan can differ slightly from the one EF Core uses. The measured values in section 7 come from this kind of run.
5. **Messages tab.** Look for `Table 'Quotes'`. Note the **scan count**, **logical reads** and the **SQL Server Execution Times** (CPU and elapsed). Expect about **1,324 logical reads** and **0 physical reads**.
6. **Execution Plan tab.** Read it right to left. Confirm:
   - A **NonClustered Index Scan** on `IX_Quotes_Author_CreatedAt_…` for the distinct author list. It stops after 50 distinct authors: 25,001 rows read in the recorded plan.
   - A **Nested Loops (Left Outer Join)**, with an **Index Seek** on the same index in the inner part. This seek is the improvement.
   - **Top** operators for the 50 authors and for the 3 quotes.
   - The result has **150 rows**.
7. Hover over an operator, or select it and press **F4**, to see **Number of Executions** and **Actual Number of Rows** for the seek.

**Why the distinct-author scan is expected.** The index is sorted by `Author`, so SQL Server can read the authors in order and stop after the 50th. The recorded plan read 25,001 rows, which matches stopping after the 50th author (50 × 500 quotes, plus one row to see the next author). The gain comes from the per-author lookups, which seek.

**The same query in the repository script.** `database/03-profile-queries.sql` has the same statement in Step C, run through `sp_executesql` with `@p0 = 50` and `@p1 = 3` (the API's values). It is the Piece 2 query, not the Piece 1 one. Step B in that script runs the Piece 1 N+1 queries, for comparison only. Steps A to D of the script must be run in Day11OptimizationDb, as in step 1 above.

**Counting the API's executions (Step D of `03-profile-queries.sql`).** Run Step D, send one request to `http://localhost:5185/api/authors/slow?authorCount=50` (the `http` profile), and run Step D again. The difference in execution count should be +1. Step D matches the two SQL fragments listed in the script. It was validated on 19 December 2026 (section 7): after one API request the status was Found and the execution count rose by one.

### E. k6 load test (Docker)

k6 runs in a container, so it is not installed on Windows. The API must be running first (section C), and Docker Desktop must be running.

From the **repository root**:

```powershell
cd D:\thinkSchool\thinkSchool-pranaliWalekar

docker run --rm -i `
  -e BASE_URL=http://host.docker.internal:5186 `
  -v "${PWD}\Day11\piece2\load-tests:/scripts" `
  grafana/k6 run /scripts/authors-with-quotes.js
```

- **`host.docker.internal`** is how a container reaches the Windows host. Inside the container, `localhost` would mean the container itself, where the API is not running.
- **Port 5186** is the `profiling` profile's port. The k6 script defaults to this port, but `BASE_URL` makes it explicit.
- **The script** is `Day11\piece2\load-tests\authors-with-quotes.js`. The folder is mounted at `/scripts` inside the container.
- **Warm-up (not reported):** 1 virtual user for 30 seconds, then a 10-second pause so the stages do not overlap.
- **Measurement:** 5 virtual users for 2 minutes, each sending the next request as soon as the previous one returns. Only this stage is reported.
- **Checks:** every response must be HTTP 200 with `requestedAuthors` equal to 50.
- **Metrics to read** in the end-of-test summary (lines ending in `{scenario:measure}`):
  - `http_req_duration`: `med` (the p50), `p(90)`, `p(95)`, `p(99)`
  - `http_reqs`: the number of requests
  - `http_req_failed`: the failure rate
  - `checks`: the share of passed checks
- **Successful run:** `checks` at 100%, `http_req_failed` at 0%, and the p99 under the target.
- **Target:** p99 **≤ 516 ms**. The measured value is 77.39 ms.

### F. Final validation checklist

- [x] `Day11OptimizationDb` exists (the seed screenshot shows it in the database box)
- [x] Migration `BoundAuthorAndIndexAuthorQuotes` applied (inferred: the index it creates exists in `dbo.Quotes`; `__EFMigrationsHistory` was not captured)
- [ ] `01-seed-quotes.sql` second run inserted 0 rows (not recorded)
- [x] `02-verify-seed.sql`: 100 authors, 500 quotes each, 0 missing, 0 unexpected, 0 duplicate `CreatedAt` (screenshot)
- [x] `IX_Quotes_Author_CreatedAt_Id` exists on `dbo.Quotes` (screenshot, `NONCLUSTERED`)
- [ ] Updated check 5 run: both rows `Verdict = OK`, with key and `INCLUDE` columns (the script was updated; the screenshot is from the earlier version)
- [x] The API runs (it served the k6 and Step D requests)
- [x] The API serves on port **5186** with `--launch-profile profiling` (k6 ran against 5186)
- [x] `GET /api/authors/slow?authorCount=50` returns **200** with `requestedAuthors` 50 (k6 checks, 100% passed)
- [ ] `authorCount=0`, `101` and `-5` return **400** with `errors.authorCount` (not recorded)
- [x] The OUTER APPLY query runs in SSMS, with an **Index Seek** in the inner part of the plan (screenshot)
- [x] SSMS reports **1,324 logical reads** for the final query (section 7)
- [x] k6 reports 0% failed requests and 100% of checks passed
- [x] k6 reports **p99 below 516 ms** (measured: 77.39 ms)
- [x] Step D: before and after one API request, +1 execution and +1,303 logical reads (section 7)

---

## 11. Known gaps and inconsistencies

These are open items and limitations. They are recorded here so that they are not mistaken for results.

1. **Profile name.** The profile key in `launchSettings.json` is `profiling` (lowercase). Use that exact name in every command.
2. **Different build configurations.** The Piece 2 measurements were collected in the default **Debug** configuration (no `-c Release`). Piece 1's load-test measurements used **Release**. The comparison is therefore not configuration-matched. A Release re-run of Piece 2 would make it matched, but it is not part of these results.
3. **Scan count and physical reads of the LINQ version** were not recorded, so that row in section 7 is incomplete.
4. **Single runs.** Each measurement is one run, and the SQL Server container is shared with Piece 1's data on the same machine. Repeat the runs before quoting these numbers as stable.
5. **NuGet vulnerability warnings** (NU1902/NU1903), inherited from the Day 7 packages. The packages were not changed in this piece.
6. **Raw SQL is not checked at compile time.** A table or column rename would only fail when the endpoint runs.
7. **Step D matching is tested once.** The two-fragment match was validated on 19 December 2026 with one request (section 7). It depends on the exact SQL text, so a change to the endpoint's SQL, or to how EF Core generates it, would stop the match. The status would then show "Not in plan cache". Re-check Step D after any change.
8. **LINQ version's SQL is not stored.** The intermediate LINQ version's SQL was generated by EF Core and is not in the repository, so `03-profile-queries.sql` cannot replay it (see the header of that script).
9. **Execution-plan file missing.** `Execution plan(11-1).sqlplan` is not in the repository. The final plan is documented from `evidences/execution-plan.png` only.
10. **No saved "before" plan image.** Piece 1's plans are recorded as text in `../piece1/EXERCISE.md`. There is no screenshot of them in the repository, so the before comparison relies on that text.
11. **Two screenshots predate the script fixes.** `01-seed-data.png` shows the old header of `01-seed-quotes.sql`, and `02-verify-seeding.png` shows check 5 before its update (no verdict columns).
12. **Piece 1 precision.** Piece 1's p99 is recorded as 5.16 s. The raw k6 output for Piece 1 is not in the repository, so the improvement factor is good to about ±0.1.
13. **Unlabelled k6 block.** The top of `evidences/k9 result.png` shows a `checks_total 1376` block without a label. It is not explained in this document.
14. **Step D counts are not reconciled.** Step D reports 1,303 logical reads for one API execution; the SSMS run reports 1,324 (section 7). See the note under the Step D validation.

## Files in this piece

```
Day11/piece2/
├── .gitignore
├── EXERCISE.md                          this document
├── QuotesApi/                           the API (OUTER APPLY endpoint, composite index migration)
│   ├── Extensions/ProfilingEndpointExtensions.cs   the endpoint: raw SQL + grouping
│   ├── Data/SqlServerQuotesDbContext.cs            Author nvarchar(100) and the index
│   ├── Migrations/SqlServer/                       includes BoundAuthorAndIndexAuthorQuotes
│   ├── Properties/launchSettings.json              http 5185, profiling 5186, https 7137
│   └── README.md                                   how to run and test the API
├── database/                            seed, verify, profile and cleanup scripts (Day11OptimizationDb)
├── evidences/                           five PNG screenshots referenced in this document
└── load-tests/authors-with-quotes.js    the k6 workload (same as Piece 1, port 5186)
```
