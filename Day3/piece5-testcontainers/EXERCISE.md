# Day 3 exercise: real SQL Server in tests with Testcontainers

## Why

In-memory SQLite is fast, but it behaves differently from SQL Server (column types, errors, locking, datetime precision). The migrations written for SQLite cannot even run on SQL Server. These tests start a real SQL Server 2022 in Docker, so SQL Server problems show up in tests and not after deploy.

## What was built

- `Testcontainers.MsSql` 4.17.0 in `Quotes.Tests.Integration`.
- `SqlServerFixture` (xUnit `IAsyncLifetime`): starts one `mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04` container before the first test and removes it after the last. The connection string comes from the container.
  - The tag is pinned to one SQL Server 2022 build (CU28 with the GDR1 security update), so every run uses the same image. When it was pinned, it had the same digest as `2022-latest`. A floating tag such as `2022-latest` could change the server between runs without any code change.
- `SqlServerCollection`: an xUnit collection fixture, so every test class shares that one container. Tests in one collection run one after another.
- `QuotesApiFactory` takes the fixture. It sets `Database:Provider=SqlServer` and uses the container's connection string with a unique database name per factory (`quotes_<guid>`).
  - The host runs in the `Testing` environment, so the developer's user-secrets (loaded only in `Development`) do not affect the tests.
  - It supplies its own JWT settings, seed user and a made-up Entra tenant.
  - `FakeClock` starts at the real current time (see "Time in the tests" below).
- The app applies the SQL Server migrations on startup (`Database.MigrateAsync()`, which also creates the database).
- Isolation: each test creates its own factory, so it gets a new database inside the shared container, and seeds its own data. No test sees another test's data.

## The fixture

`Quotes.Tests.Integration/Support/SqlServerFixture.cs`:

```csharp
using Testcontainers.MsSql;

namespace Quotes.Tests.Integration.Support;

// Starts one real SQL Server 2022 in Docker before the first test and removes it after the last.
// All test classes share this one container; each test gets its own database inside it.
public sealed class SqlServerFixture : IAsyncLifetime
{
    // Pinned to one SQL Server 2022 build (CU28 + GDR1 security update) so every run uses the same
    // image. When pinned it was the same image as "2022-latest". Update the tag on purpose to move.
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04").Build();

    // Points at the container's server. The factory adds a unique database name to it.
    public string ConnectionString => _container.GetConnectionString();

    // The first run downloads the image, so this can take a few minutes.
    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
```

`Quotes.Tests.Integration/Support/SqlServerCollection.cs`, which shares it:

```csharp
namespace Quotes.Tests.Integration.Support;

// Tells xUnit to create one SqlServerFixture and share it with every test class marked
// [Collection(SqlServerCollection.Name)]. Tests in one collection run one after another.
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}
```

## Proof that the tests use SQL Server

`StartupTests.Startup_AppliesAllMigrations` takes the app's own `QuotesDbContext` from the app's service container and checks:

- `db.Database.IsSqlServer()` is true.
- The context is a `SqlServerQuotesDbContext`.
- The connected database name starts with `quotes_`, so it is this test's own database.
- Both SQL Server migrations are applied: `InitialSqlServer` and `MakeCollectionOwnerIdString`.
- No migrations are pending.

## What the tests cover

The project has 70 test cases.

| File | Cases | Covers |
| --- | --- | --- |
| `QuotesEndpointTests` | 13 | List, get, create and delete quotes: paging, validation, 401, 403, ownership |
| `AuthEndpointTests` | 6 | Login, refresh, expiry and logout through the API |
| `RefreshTokenTests` | 7 | Rotation in the database, reuse detection, logout with an old token, competing refreshes, family locking |
| `TokenIssuerTests` | 3 | A token with a missing, null or empty issuer gets 401, not 500 |
| `EntraAuthenticationTests` | 13 | Scheme selection and the real `EntraJwt` scheme |
| `CollectionEndpointTests` | 22 | Collection authentication, write scope, ownership, items |
| `CollectionConflictTests` | 3 | Duplicate items (409) and other database errors (500) |
| `BadRequestTests` | 2 | Malformed JSON and a missing query value get 400, not 500 |
| `StartupTests` | 1 | SQL Server provider and migrations |

## Authentication

The API accepts two kinds of bearer token. The `DynamicAuth` policy scheme reads the issuer and forwards to one of them; it validates nothing itself.

| | `InternalJwt` | `EntraJwt` |
| --- | --- | --- |
| Chosen when the issuer | is anything else, or cannot be read | starts with `https://login.microsoftonline.com/` or `https://sts.windows.net/` |
| Signature | HS256, the API's own key | RS256, the tenant's public keys |
| Write permission | `scope: quotes.write` | `scp: access_as_user` |

In tests, the Entra tokens are signed with an RSA key generated for the run. The factory gives `EntraJwt` the matching public key and the test tenant's issuer from memory, instead of downloading them from Microsoft. The app's validation rules are not changed. `InternalJwt` accepts only HS256, so an accepted RS256 token shows that `EntraJwt` ran.

The tests do not cover downloading Microsoft's metadata, key rotation, or a real Entra token.

## Refresh tokens

- Each login starts a token family. Each refresh token works once.
- **Rotation:** the old token is revoked and its replacement is stored in one transaction. The revoke is conditional (`RevokedAt IS NULL`), so only one request can win.
- **Reuse detection:** presenting an already-replaced token, or losing that race, revokes the whole family and logs a `SECURITY` warning.
- **Logout** revokes the whole family of the presented token.
- **Family lock:** rotation and revocation first lock the family's first row until their transaction ends, so they cannot overlap for one family.

The two lock tests pause one operation just before it commits, check with `NOWAIT` that the first row is locked (SQL Server error 1222), and check that SQL Server reports the other operation as blocked. They show that the lock is held and that the other operation waits. They do not show that no deadlock can happen.

## Collections

| Request | Needs |
| --- | --- |
| `GET /api/collections/{id}` | any signed-in user |
| `POST /api/collections` | write permission; returns 201 with a `Location` header |
| `POST /api/collections/{id}/items`, `DELETE .../items/{quoteId}` | write permission, and to be the owner |

The owner is `{issuer}|{subject}` from the verified token. A client cannot set it. The same subject from a different issuer is a different owner.

## What SQL Server showed

- **Duplicate collection item (error 2627).** The service recognised only SQLite's duplicate-key error. On SQL Server, a request that had read the collection before another request added the same quote would have returned 500. It now returns 409. Error 2601 is not handled: it is for unique indexes, and `CollectionItems` is protected by its primary key.
- **Revocation next to rotation.** By reasoning about SQL Server's row locks, revoking a family while a rotation is uncommitted might miss the new token. This was not reproduced. The family lock removes the overlap.
- **Migrations are provider-specific,** as described below.
- **Dates: no difference seen so far.** Dates are stored as `datetimeoffset` on SQL Server and as text on SQLite. SQLite cannot sort by `DateTimeOffset` through EF Core, but the app only sorts quotes by ID, so that never came into play. No test reads a stored date back and compares it exactly, so precision is not proven either way.

## Time in the tests: two clocks

- `IClock` (replaced by `FakeClock`) is used when tokens are issued and when refresh-token expiry is checked.
- The JWT bearer handler checks access-token expiry against the real system time. `InternalJwt` allows no grace period; `EntraJwt` keeps the default five minutes.

`FakeClock` starts at the real current time, so both clocks agree when a test starts, and access tokens issued by login work for real requests. A fixed past date would make every login-issued access token already expired. Moving the fake clock forward expires refresh tokens, not access tokens; the expired-access-token tests sign a token with an expiry in the real past.

## Changes to the API

The app still uses SQLite by default. `Database:Provider=SqlServer` switches it.

| Area | Change |
| --- | --- |
| `QuotesApi.csproj` | SQL Server provider; package updates (see "Packages") |
| `Extensions/InfrastructureExtensions.cs` | Picks `UseSqlite` or `UseSqlServer` from `Database:Provider`; an unknown value throws |
| `Data/` | `SqlServerQuotesDbContext` (same model, own migrations); `Collections.OwnerId` is text, up to 512 characters |
| `Extensions/AuthSchemes.cs` | A missing issuer is rejected with 401 |
| `Repositories/RefreshTokenRepository.cs`, `Services/AuthService.cs` | Atomic rotation, family lock, logout revokes the family |
| `Extensions/CollectionEndpointExtensions.cs`, `UserIdentity.cs` | Authentication, ownership, `GET`, 201 |
| `Services/CollectionService.cs` | SQL Server duplicate-key handling |
| `Middleware/ExceptionMiddleware.cs` | A request that cannot be read returns 400, not 500 (it did in `Development`) |

## Two migration sets

SQLite migrations use SQLite column types (`TEXT`, `INTEGER`), so they cannot run on SQL Server. Each provider keeps its own set and its own model snapshot.

| Provider | Context | Folder |
| --- | --- | --- |
| SQLite | `QuotesDbContext` | `QuotesApi/Migrations` |
| SQL Server | `SqlServerQuotesDbContext` | `QuotesApi/Migrations/SqlServer` |

After a model change, add a migration for **both**, from the `QuotesApi` folder (needs the `dotnet-ef` tool):

```
dotnet ef migrations add <Name> --context QuotesDbContext
dotnet ef migrations add <Name> --context SqlServerQuotesDbContext --output-dir Migrations/SqlServer -- --Database:Provider SqlServer
```

The tests apply only the SQL Server set. Nothing automated checks the SQLite set.

Cost: two migrations to keep in step. Benefit: `dotnet run` still works with no Docker.

### `MakeCollectionOwnerIdString`: existing data and rollback

- Upgrading changes `OwnerId` from a number to text. Old values such as `1` match no `{issuer}|{subject}`, so those collections can be read but not changed. They are not converted, because the old values came from clients and name no issuer.
- Rolling back on SQL Server is expected to fail once an owner is in the new format, because that text cannot become a number.
- Rolling back on SQLite may succeed and leave text in a number column, which the old code would misread. Back up `quotes.db` first.
- Neither rollback has been tried.

## Packages

EF Core packages are at 10.0.16. `Microsoft.Bcl.Cryptography` 10.0.16 is referenced directly because the version otherwise pulled in (10.0.2) has a known vulnerability. To check again:

```
dotnet list package --vulnerable --include-transitive
```

## Run locally

Docker must be running. The first run downloads the SQL Server image (about 1.5 GB to download, 2.2 GB on disk).

```
cd Quotes.Tests.Integration
dotnet test
```

## CI

`.github/workflows/day3-piece5-tests.yml`:

```yaml
name: Day 3 piece 5 integration tests

on:
  push:
    paths:
      - "Day3/piece5-testcontainers/**"
      - ".github/workflows/day3-piece5-tests.yml"
  pull_request:
    paths:
      - "Day3/piece5-testcontainers/**"
      - ".github/workflows/day3-piece5-tests.yml"

# The job only needs to read the code.
permissions:
  contents: read

jobs:
  integration-tests:
    # GitHub's Ubuntu runners already have Docker, which Testcontainers needs.
    runs-on: ubuntu-latest
    # Stops a stuck container start or test, instead of waiting for GitHub's 6-hour default.
    timeout-minutes: 20

    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      # Starts a real SQL Server 2022 container (the image is pulled on first use), then removes it.
      - name: Run integration tests
        run: dotnet test Day3/piece5-testcontainers/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj --nologo
```

It runs for pushes and pull requests that change this piece or the workflow. A failing test fails the job. GitHub's runners already have Docker. The image is pulled on each run (no caching was added). The job has read-only access to the code and a 20-minute limit. It does not upload results or measure coverage.

## Test run output

Latest local run, 2026-12-27, `dotnet test` with Docker:

```
Test summary: total: 70, failed: 0, succeeded: 70, skipped: 0, duration: 238.7s
```

Earlier, before the standardisation, on 2026-12-15 (local Docker Desktop 29.10.1, image `2022-CU28-GDR1-ubuntu-22.04`), the suite then had 26 tests:

```
Test Run Successful.
Total tests: 26
     Passed: 26
 Total time: 1.1510 Minutes
```

## Limitations

- **Parallel refreshes log the user out.** A client that sends the same refresh token twice at once gets its whole family revoked, including the pair returned to the first request. Clients should refresh one at a time.
- A deadlock between transactions is possible in principle. There are no automatic retries.
- An access token stays valid until it expires, even after logout.
- Any signed-in user can read any collection, including the owner's issuer and subject.
- Changing `Jwt:Issuer` or the Entra tenant would lock owners out of their collections.
- Quote owners are still stored as the subject only, without the issuer.
- Only Entra v2 tokens are expected to work. `sts.windows.net` tokens are routed to `EntraJwt`, but the expected issuer comes from the v2 metadata (not tested).
- There are no endpoints to rename or delete a collection.
- The API's SQLite behaviour is not covered by this test project.
- Each test's `quotes_<guid>` database stays in the container until the container is removed at the end of the run.
