# Day 3 exercise: real SQL Server in tests with Testcontainers

## Why

In-memory SQLite is fast, but it behaves differently from SQL Server (column types, collation, datetime precision). The migrations written for SQLite cannot even run on SQL Server. These tests start a real SQL Server 2022 in Docker, so SQL Server problems show up in tests and not after deploy.

## What was built

- `Testcontainers.MsSql` 4.17.0 in `Quotes.Tests.Integration`.
- `SqlServerFixture` (xUnit `IAsyncLifetime`): starts one `mcr.microsoft.com/mssql/server:2022-latest` container before the first test and removes it after the last. The connection string comes from the container.
- `SqlServerCollection`: a collection definition, so every test class shares that one container.
- `QuotesApiFactory` now takes the fixture. It sets `Database:Provider=SqlServer` and uses the container's connection string with a unique database name per test (`quotes_<guid>`). `FakeClock` is unchanged.
- The app applies the SQL Server migrations on startup (`Database.MigrateAsync()`, which also creates the database).
- Isolation: each test creates its own factory, so it gets a new database inside the shared container, and seeds its own data. No test sees another test's data.
- The same 13 tests as piece 4. Only the test setup changed, not the assertions.

## Changes to the API

The app still uses SQLite by default. `Database:Provider=SqlServer` switches it.

| File | Change |
| --- | --- |
| `QuotesApi.csproj` | Added `Microsoft.EntityFrameworkCore.SqlServer` 10.0.0 |
| `Extensions/InfrastructureExtensions.cs` | Picks `UseSqlite` or `UseSqlServer` from `Database:Provider`; an unknown value throws |
| `Data/QuotesDbContext.cs` | Added a protected constructor so a subclass can pass its own options |
| `Data/SqlServerQuotesDbContext.cs` | New. Same model, its own migrations |
| `Migrations/SqlServer/` | New. One migration, `InitialSqlServer`, with SQL Server column types |

The 6 SQLite migrations are unchanged.

## Two migration sets

SQLite migrations use SQLite column types (`TEXT`, `INTEGER`), so they cannot run on SQL Server. Each provider keeps its own set. After a model change, add a migration for both, from the `QuotesApi` folder:

```
dotnet ef migrations add <Name> --context QuotesDbContext
dotnet ef migrations add <Name> --context SqlServerQuotesDbContext --output-dir Migrations/SqlServer -- --Database:Provider SqlServer
```

Cost: two migrations to keep in step. Benefit: `dotnet run` still works with no Docker.

## Run locally

Docker must be running. The first run downloads the SQL Server image (about 1.5 GB to download, 2.2 GB on disk).

```
cd Quotes.Tests.Integration
dotnet test
```

## CI

`.github/workflows/day3-piece5-tests.yml` runs `dotnet test` on `ubuntu-latest` for pushes and pull requests that change `Day3/piece5-testcontainers`. GitHub's runners already have Docker. The image is pulled on each run (no caching was added).

## Test run output

Command: `dotnet test` in `Quotes.Tests.Integration`, with the image already pulled.

```
Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 32 s
```

Wall-clock time for the whole command, including the container start: about 85 seconds. An earlier run of the same tests took 19 seconds, so the time varies. Piece 4 on in-memory SQLite took about 7 seconds. Each test now creates and migrates its own database on a real server, which is the price of the realism.

## Notes

- All 13 tests passed on SQL Server with no changes to the test assertions, so none of them depended on SQLite-only behaviour.
- No test targets a specific SQL Server quirk (collation, isolation level, datetime precision). That is possible follow-up work.
- NuGet prints security warnings (NU1902, NU1903) for `System.Security.Cryptography.Pkcs` 9.0.4 and `SQLitePCLRaw` 2.1.11. They do not affect the tests and were left as they are.
