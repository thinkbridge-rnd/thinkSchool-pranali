# Day 11 – Piece 2: Make the slow endpoint faster

Status: **checkpoint**. The code changes are in place. The measurements and the generated migration are **PENDING**: they have not been run yet and no result is claimed here.

## Goal

Reduce the p99 latency of `GET /api/authors/slow?authorCount=50` by **at least 10×**.

| | Value | Source |
|---|---|---|
| Piece 1 baseline p50 | **3.37 s** | Piece 1, measured scenario (5 VUs, 2 min, after a 30 s warm-up) |
| Piece 1 baseline p99 | **5.16 s** | Piece 1, same run |
| **Target p99** | **≤ 516 ms** | 5.16 s ÷ 10 |
| Target achieved? | **PENDING** | not measured yet |

The Piece 1 baseline is in `../piece1/EXERCISE.md`. Piece 1 is not changed by this piece.

## Why the endpoint is slow (Piece 1 findings)

**Problem 1: N+1 database round trips.** The endpoint asked the database for the authors, then sent **one more query per author**. With `authorCount=50` that is 51 round trips per request, and the count grows with `authorCount`.

**Problem 2: full clustered index scans.** `Quotes.Author` was `nvarchar(max)` with no index. SQL Server cannot use `nvarchar(max)` as an index key, so each query read the whole table: 2,009 logical reads per query, even when it returned 3 rows. One request therefore read 102,459 pages (Piece 1, measured through the plan-cache counters).

## What Piece 2 changes

| Change | Where | Addresses |
|---|---|---|
| One server-side EF Core LINQ projection replaces the loop: the authors and each author's latest 3 quotes come back in a single SQL statement | `QuotesApi/Extensions/ProfilingEndpointExtensions.cs` | Problem 1 |
| `Quotes.Author` becomes `nvarchar(100)` (the same limit `CreateQuoteRequest` already enforces with `[StringLength(100)]`) | `QuotesApi/Data/SqlServerQuotesDbContext.cs` | Problem 2 (enables indexing) |
| Composite index `IX_Quotes_Author_CreatedAt_Id` on `(Author, CreatedAt DESC, Id DESC) INCLUDE (Text)` | `QuotesApi/Data/SqlServerQuotesDbContext.cs` | Problem 2 |
| Response contract unchanged (`SlowAuthorsResponse`, 1–100 validation, 400 errors) | unchanged | — |
| Database `Day11OptimizationDb`, UserSecretsId `a71c9e42-…`, ports 5185 / 5186 / 7137 | `appsettings.json`, `QuotesApi.csproj`, `Properties/launchSettings.json` | isolation from Piece 1 |
| k6 workload identical to Piece 1; only the default port changes (5184 → 5186) | `load-tests/authors-with-quotes.js` | — |

### Why the index is built this way

- **`Author` first:** the endpoint filters by one author and, for the author list, groups by author.
- **`CreatedAt DESC, Id DESC`:** the latest quotes come out already in order, so no sort is needed. `Id` breaks ties.
- **`INCLUDE (Text)`:** the index holds everything the query returns, so SQL Server does not need to visit the table (a covering index).
- **Key size:** `nvarchar(100)` (200 bytes) + `datetimeoffset` (10 bytes) + `int` (4 bytes) is well under SQL Server's 1,700-byte limit for nonclustered keys.

## Expected SQL (to verify)

The shape we expect is **one** statement with a correlated `TOP (3)` per author (`OUTER APPLY`). The exact text must be captured from the EF Core log after the first run and compared with this shape.

```sql
-- EXPECTED SHAPE ONLY. Replace with the captured SQL before writing results.
SELECT TOP(@p) [t].[Author], [t0].[Id], [t0].[Text], [t0].[CreatedAt], ...
FROM (SELECT DISTINCT [q].[Author] FROM [Quotes] AS [q]) AS [t]
OUTER APPLY (SELECT TOP(3) ... FROM [Quotes] AS [q0] WHERE [q0].[Author] = [t].[Author] ORDER BY ...) AS [t0]
ORDER BY [t].[Author], ...
```

## Before / after: execution plan and logical reads

**PENDING.** Run the same steps as Piece 1 (`database/03-profile-queries.sql`) on both versions.

| Measurement | Before (Piece 1 SQL) | After (Piece 2 SQL) |
|---|---|---|
| Round trips per request | 51 (from Piece 1) | **PENDING** |
| Logical reads per query (`Quotes`) | 2,009 (from Piece 1) | **PENDING** |
| Plan operator for the author query | Clustered Index Scan (from Piece 1) | **PENDING** |
| Plan operator for the latest-quotes query | Clustered Index Scan + Filter (from Piece 1) | **PENDING** |
| Missing Index recommendation | none | **PENDING** |
| Logical reads per request (calculated) | 102,459 (from Piece 1) | **PENDING** |

## Before / after: k6 latency

**PENDING.** The same k6 workload is used for both runs (5 VUs, 2 min, 30 s warm-up, same URL path and checks; port 5186 for Piece 2).

| Metric (measured scenario) | Piece 1 (baseline) | Piece 2 |
|---|---|---|
| p50 | 3.37 s | **PENDING** |
| p90 | 4.22 s | **PENDING** |
| p95 | 4.62 s | **PENDING** |
| **p99** | **5.16 s** | **PENDING** (target ≤ 516 ms) |
| Requests | 175 | **PENDING** |
| Failed requests | 0 | **PENDING** |

Piece 1 numbers come from `../piece1/EXERCISE.md`. Each Piece 2 value must come from a new run, not from the target.

## Setup and reproduction

These are the steps to reproduce the checkpoint independently. Run them yourself.

### 1. Prerequisites
- SQL Server 2022 container `day8-sqlserver` on `localhost,1433` (same as Piece 1)
- .NET 10 SDK, Docker (for k6)

### 2. Set the user-secrets (once, not committed)
From `Day11/piece2/QuotesApi`, set the same four keys as in Piece 1, with **Piece 2's own** database name in the connection string:
```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=Day11OptimizationDb;User Id=sa;Password=<your password>;TrustServerCertificate=True;Application Name=QuotesApi-Day11-Opt"
dotnet user-secrets set "Jwt:SigningKey" "<a random key, at least 32 characters>"
dotnet user-secrets set "Seed:Email" "<your email>"
dotnet user-secrets set "Seed:Password" "<your password for the seed user>"
```
Replace the placeholders with your own values. Never commit them. The UserSecretsId `a71c9e42-6d35-4b80-9f21-c8e7d4a53016` keeps these separate from Piece 1 and Day 7.

### 3. Generate the migration (**PENDING, required before the index exists**)
The index and the `nvarchar(100)` change are in the model, but the migration is generated by EF, not written by hand. From `Day11/piece2/QuotesApi`:
```powershell
dotnet ef migrations add BoundAuthorAndIndexAuthorQuotes --context SqlServerQuotesDbContext --output-dir Migrations/SqlServer
dotnet build
```
Check that the new file is in `Migrations/SqlServer/` and that it contains `AlterColumn` for `Author` and `CreateIndex` for `IX_Quotes_Author_CreatedAt_Id`. Then commit the generated files with the rest of the change.

### 4. Start the API (creates the database and applies migrations)
```powershell
dotnet run --launch-profile http        # port 5185, Development: SQL logging on
```
EF creates `Day11OptimizationDb` and applies every migration, including the new one.

### 5. Seed and verify (SSMS)
Open `database/01-seed-quotes.sql`, choose **Day11OptimizationDb** in the database box, press F5. Then run `02-verify-seed.sql`. The expected result is the same as Piece 1: 100 authors, 500 quotes each, 50,000 rows.

### 6. Profile (PENDING)
Run `database/03-profile-queries.sql`. Its Step B/C text and Step D patterns still match the **Piece 1** SQL. Update them with the captured SQL from step 4 before using them for the "after" values.

### 7. Load test
```powershell
dotnet run -c Release --launch-profile profiling     # port 5186
docker run --rm -i -e BASE_URL=http://host.docker.internal:5186 -v "${PWD}\..\load-tests:/scripts" grafana/k6 run /scripts/authors-with-quotes.js
```
Run one API at a time, because both pieces share the same SQL Server container.

## Ports

| Purpose | Launch profile | Environment | URL |
|---|---|---|---|
| SQL capture | `http` | Development | `http://localhost:5185` |
| Load test | `profiling` (Release) | Profiling | `http://localhost:5186` |
| HTTPS | `https` | Development | `https://localhost:7137` |

Piece 1 uses 5183 / 5184 / 7136, so both pieces can run side by side.

## Known issues

- **4 NuGet vulnerability warnings** (NU1902/NU1903), inherited from the Day 7 packages. Packages were not changed in this piece.
- **`QuotesApi/README.md`** is copied from Piece 1 and still describes the SQLite setup. It needs updating (**PENDING**).
- The **Piece 2 profiling script** (`database/03-profile-queries.sql`) still contains the Piece 1 SQL until step 6 is done.

## Files in this piece

```
Day11/piece2/
├── .gitignore
├── EXERCISE.md                      this document
├── QuotesApi/                       copy of piece1/QuotesApi, with the Piece 2 changes listed above
├── database/                        seed, verify, profile and cleanup, guarded to Day11OptimizationDb
└── load-tests/authors-with-quotes.js   the Piece 1 k6 workload, port 5186
```
