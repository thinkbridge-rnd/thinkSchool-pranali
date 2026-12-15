# Day 3 exercise: real SQL Server in tests with Testcontainers

## Why

In-memory SQLite is fast, but it behaves differently from SQL Server (column types, collation, datetime precision). The migrations written for SQLite cannot even run on SQL Server. These tests start a real SQL Server 2022 in Docker, so SQL Server problems show up in tests and not after deploy.

## What was built

- `Testcontainers.MsSql` 4.17.0 in `Quotes.Tests.Integration`.
- `SqlServerFixture` (xUnit `IAsyncLifetime`): starts one `mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04` container before the first test and removes it after the last. The connection string comes from the container.
  - The tag is pinned to one SQL Server 2022 build (CU28 with the GDR1 security update), so every run uses the same image. When it was pinned, it had the same digest as `2022-latest`. A floating tag such as `2022-latest` could change the server between runs without any code change.
- `SqlServerCollection`: a collection definition, so every test class shares that one container.
- `QuotesApiFactory` takes the fixture. It sets `Database:Provider=SqlServer` and uses the container's connection string with a unique database name per test (`quotes_<guid>`).
  - The host runs in the `Testing` environment, so the developer's user-secrets (loaded only in `Development`) do not affect the tests.
  - `FakeClock` starts at the real current time (see "Time in the tests" below).
- The app applies the SQL Server migrations on startup (`Database.MigrateAsync()`, which also creates the database).
- Isolation: each test creates its own factory, so it gets a new database inside the shared container, and seeds its own data. No test sees another test's data.
- The same 26 tests as Day 3 piece 4 (integration tests, merged in PR #4), run here on SQL Server. Each test class adds `[Collection(SqlServerCollection.Name)]` and takes the `SqlServerFixture` in its constructor; the assertions are the same as piece 4. `StartupTests` is the one exception: it checks SQL Server instead of in-memory SQLite (see below).
- `Support/ApiTestHelpers.cs` and `Support/TestTokens.cs` are the same as piece 4.

## Proof that the tests use SQL Server

`StartupTests.Startup_AppliesAllMigrations` takes the app's own `QuotesDbContext` from the app's service container and checks:

- `db.Database.IsSqlServer()` is true.
- The context is a `SqlServerQuotesDbContext`.
- The connected database name starts with `quotes_`, so it is this test's own database.
- The applied migrations contain `20261210045116_InitialSqlServer`, the SQL Server migration. The SQLite migrations cannot run on SQL Server.
- No migrations are pending.

Every test class uses the same factory, with `Database:Provider=SqlServer` and the container's connection string, so all 26 tests run against SQL Server.

## What the 26 tests cover

Every endpoint has at least one success test and one failure test.

| Endpoint | Success | Failure |
| --- | --- | --- |
| `GET /api/quotes` | 3 quotes created, page 1 (size 2) returns the first two in order, page 2 returns the third | page 0 returns 400 ProblemDetails naming `pagination` |
| `GET /api/quotes/{id}` | existing quote returns 200 with its data | missing quote returns 404 |
| `POST /api/quotes` | valid request returns 201 and the owner comes from the token; Entra-style token with `scp: access_as_user` returns 201 | no token returns 401; expired token returns 401 with `invalid_token`; token without `quotes.write` returns 403; author too short returns 400 ProblemDetails naming `author` |
| `DELETE /api/quotes/{id}` | owner returns 204 and the quote is then gone (404) | no token returns 401 and the quote remains; not the owner returns 403 and the quote remains |
| `POST /api/auth/login` | returns tokens, `expires_in` 900, and the access token can create a quote | wrong password returns 401 |
| `POST /api/auth/refresh` | returns 200 and a new (rotated) refresh token | refresh works before expiry, then returns 401 after the fake clock moves 8 days |
| `POST /api/auth/logout` | returns 204, and the same refresh token then returns 401 | missing refresh token returns 400 ProblemDetails naming `refresh_token` |
| `POST /api/collections` | returns 200 with id, name, owner and no items | missing owner returns 400 ProblemDetails naming `ownerId` |
| `POST /api/collections/{id}/items` | returns 200 with the item, and `addedAt` equals the fake clock time | missing quote returns 404 ProblemDetails |
| `DELETE /api/collections/{id}/items/{quoteId}` | returns 204, the quote can be added again (so it was removed), and the quote itself still exists | quote not in the collection returns 404 |
| Startup | SQL Server provider, `SqlServerQuotesDbContext`, the test's own `quotes_` database, `InitialSqlServer` applied, none pending | |

## Time in the tests: two clocks

- `IClock` (replaced by `FakeClock`) is used when tokens are issued and when refresh-token expiry is checked.
- The JWT bearer handler checks access-token expiry against the real system time, with no grace period.

`FakeClock` starts at the real current time, so both clocks agree when a test starts, and access tokens issued by login work for real requests. A fixed past date would make every login-issued access token already expired. Moving the fake clock forward expires refresh tokens, not access tokens; the expired-access-token test uses a token signed with an expiry in the real past.

## Write access: Microsoft Entra users

The API matches Day 3 piece 2 and piece 4 on `main`: the `can-edit-quotes` policy accepts an internal token with `scope: quotes.write`, or a Microsoft Entra token with `scp: access_as_user` (`Policies.HasWriteAccess`). The Entra-style test signs its token with the test key, so it checks the policy, not Microsoft's signature validation.

## Known existing issue: collection endpoints have no authorization

The collection endpoints do not require a token, and `ownerId` is taken from the request body. This existed before this piece and is not part of this exercise, so the behavior was left unchanged. The tests call these endpoints the way the API works today.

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

Command: `dotnet test` in `Quotes.Tests.Integration`.

Result on 2026-12-15, local Docker Desktop 29.10.1, image `2022-CU28-GDR1-ubuntu-22.04`:

```
Test Run Successful.
Total tests: 26
     Passed: 26
 Total time: 1.1510 Minutes
```

The Testcontainers log showed the SQL Server container starting (ready after about 23 seconds) and being deleted after the last test.

Earlier result with the original 13 tests, image already pulled: `Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 32 s`. Piece 4 on in-memory SQLite is faster. Each test here creates and migrates its own database on a real server, which is the price of the realism.

## Notes

- The piece 4 tests needed no SQL Server-specific changes, so none of them depended on SQLite-only behaviour.
- No test targets a specific SQL Server quirk (collation, isolation level, datetime precision). That is possible follow-up work.
- Each test's `quotes_<guid>` database stays in the container until the container is removed at the end of the run.
- NuGet prints security warnings (NU1902, NU1903) for `System.Security.Cryptography.Pkcs` 9.0.4, `Microsoft.Bcl.Cryptography` 10.0.2 and `SQLitePCLRaw.lib.e_sqlite3` 2.1.11, which the API pulls in indirectly. They do not affect the tests and were left as they are.
