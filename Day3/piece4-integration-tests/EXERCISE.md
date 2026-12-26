# Day 3 exercise: integration tests with WebApplicationFactory

## What was built

- Test project `Quotes.Tests.Integration` using `Microsoft.AspNetCore.Mvc.Testing`, xUnit, and FluentAssertions 7.x.
- `QuotesApiFactory` starts the real API in memory through `WebApplicationFactory<Program>`.
  - The database is an in-memory SQLite database. The factory replaces the connection string, which the API's own `AddDbContext` reads. The connection stays open for the life of the factory, so the migrated tables remain available to the test.
  - `IClock` is replaced with `FakeClock`, which the test controls.
  - The host runs in the `Testing` environment, so the developer's user-secrets (loaded only in `Development`) do not affect the tests.
  - Routing, authentication, internal JWT validation, authorization policies, validation, and EF Core migrations are all the real code. The one exception is the Entra signature check, replaced as described under "Microsoft Entra tokens in the tests".
- Isolation: each test creates its own `QuotesApiFactory`, so it gets its own database (a new GUID name), its own clock, and its own `HttpClient`. No test shares state with another.
- `Support/ApiTestHelpers.cs` holds shared steps: create a quote through the API, log in as the seed user, and check a validation ProblemDetails response.
- 44 integration tests in total.

## Two sample tests

### 1. Happy path: a token issued by login can create a quote

```csharp
[Fact]
public async Task Login_ValidCredentials_ReturnsTokensThatAuthenticateRequests()
{
    // Arrange
    await using var factory = new QuotesApiFactory();
    var client = factory.CreateClient();

    // Act
    var response = await ApiTestHelpers.LoginAsSeedUserAsync(client);

    // Assert
    response.StatusCode.Should().Be(HttpStatusCode.OK);
    var body = await response.Content.ReadFromJsonAsync<JsonElement>();
    var accessToken = body.GetProperty("access_token").GetString();
    accessToken.Should().NotBeNullOrEmpty();
    body.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();
    body.GetProperty("expires_in").GetInt32().Should().Be(900);

    // The seed user has quotes.write by default, so the issued token must be able to create a quote.
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    var create = await client.PostAsJsonAsync("/api/quotes", new { author = "Bob", text = "Hello there" });
    create.StatusCode.Should().Be(HttpStatusCode.Created);
}
```

### 2. Error path: validation returns ProblemDetails that names the field

```csharp
[Fact]
public async Task PostQuote_AuthorTooShort_Returns400ProblemDetails()
{
    // Arrange
    await using var factory = new QuotesApiFactory();
    var client = factory.CreateClient();
    client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));
    var tooShort = new { author = "a", text = "Hello there" };

    // Act
    var response = await client.PostAsJsonAsync("/api/quotes", tooShort);

    // Assert
    await response.ShouldBeValidationProblemForAsync("author");
}
```

`ShouldBeValidationProblemForAsync` checks the status is 400, the content type is `application/problem+json` (and is not missing), the body's `status` is 400, and `errors` contains the named field.

## What the 44 tests cover

Every endpoint has at least one success test and one failure test. Most tests send real HTTP requests to the in-memory API; one rotation test calls the refresh-token repository directly.

| Endpoint | Success | Failure |
| --- | --- | --- |
| `GET /api/quotes` | 3 quotes created, page 1 (size 2) returns the first two in order, page 2 returns the third | page 0 returns 400 ProblemDetails naming `pagination` |
| `GET /api/quotes/{id}` | existing quote returns 200 with its data | missing quote returns 404 |
| `POST /api/quotes` | valid request returns 201 and the owner comes from the token; Entra token with `scp: access_as_user` returns 201 | no token returns 401; expired token returns 401 with `invalid_token`; token without `quotes.write` returns 403; Entra token without `access_as_user` returns 403; missing, null or empty issuer returns 401; author too short returns 400 ProblemDetails naming `author` |
| `DELETE /api/quotes/{id}` | owner returns 204 and the quote is then gone (404); the same for an Entra owner | no token returns 401 and the quote remains; not the owner returns 403 and the quote remains |
| `POST /api/auth/login` | returns tokens, `expires_in` 900, and the access token can create a quote | wrong password returns 401 |
| `POST /api/auth/refresh` | returns 200 and a new (rotated) refresh token | refresh works before expiry, then returns 401 after the fake clock moves 8 days; reusing a rotated token returns 401 and revokes the newer one; losing the rotation returns 401 and revokes the family |
| `POST /api/auth/logout` | returns 204, and the same refresh token then returns 401; logout with an already rotated token also revokes the newer one | missing refresh token returns 400 ProblemDetails naming `refresh_token` |
| `GET /api/collections/{id}` | the `Location` of a new collection returns it with its owner | missing collection returns 404 |
| `POST /api/collections` | returns 201 with the caller as `issuer\|subject` owner; an `ownerId` in the body is ignored | no token returns 401; no write permission returns 403; name too short returns 400 ProblemDetails naming `name` |
| `POST /api/collections/{id}/items` | returns 200 with the item, and `addedAt` equals the fake clock time; an Entra user can add to their own collection | no token returns 401; not the owner returns 403 and nothing is added; the same subject from another issuer returns 403; missing quote returns 404 ProblemDetails |
| `DELETE /api/collections/{id}/items/{quoteId}` | returns 204, the collection is then empty, and the quote itself still exists; an Entra user can remove from their own collection | no token returns 401; not the owner returns 403 and the item remains; quote not in the collection returns 404 |
| Refresh-token repository | rotating one token from two scopes succeeds once and stores one replacement | the second rotation returns false |
| Startup | the test database is the in-memory one (`Mode=Memory`), migrations are applied, none are pending | |

## Time in the tests: two clocks

The app uses two clocks:

- `IClock` (replaced by `FakeClock`): used when tokens are issued and when refresh-token expiry is checked.
- The real system time: used by the JWT bearer handler to check access-token expiry (with no grace period).

`FakeClock` starts at the real current time, so both clocks agree when a test starts. Access tokens issued by login are therefore valid for real requests, which the successful-login test proves. An earlier version fixed the fake clock at 2026-12-09 10:00, which made every login-issued access token already expired in real time.

What the fake clock proves:

- The refresh-expiry test first refreshes successfully (control step), then moves the fake clock 8 days forward and gets 401 for the newest, unused refresh token. The control step shows the 401 is caused by expiry, not by a broken refresh endpoint.
- The add-item test checks `addedAt` equals the fake clock time.

Limit: moving the fake clock does not expire an access token, because access-token expiry uses real time. The expired-access-token test uses a token signed with an expiry in the real past instead.

## Microsoft Entra tokens in the tests

The `can-edit-quotes` policy accepts an internal token with `scope: quotes.write`, or a Microsoft Entra token with `scp: access_as_user` (`Policies.HasWriteAccess`).

Test Entra tokens carry a made-up Entra issuer and audience, so they go through the real routing to the `EntraJwt` scheme. Only Microsoft can sign real ones, so `QuotesApiFactory` overrides that scheme for tests: it checks an HMAC test key and does not download Microsoft's metadata. Issuer, audience and expiry are still checked.

**These tests do not prove that a real Microsoft-issued token passes signature validation.**

## Changes made after the first 26 tests

| Area | Before | Now |
| --- | --- | --- |
| Null token issuer | 500 | 401 |
| Refresh rotation | two requests could both succeed | atomic; a lost rotation revokes the family |
| Logout | revoked one token | revokes the token family |
| Collection endpoints | open, `ownerId` from the request body | token required, owner taken from the token, only the owner can change items |
| `OwnerId` | integer | `issuer\|subject` string (migration `MakeCollectionOwnerIdString`) |
| Collection create and read | 200, no GET | 201, `GET /api/collections/{id}` |

See [`QuotesApi/README.md`](QuotesApi/README.md) for the behaviour, the migration warnings and the known limitations.

## Not covered

- Validation of a real Microsoft-signed token
- The `OwnerId` migration on a database that already holds collections, and its rollback
- Truly simultaneous refresh requests: the rotation tests force the order of events one after another
- `DELETE` without the `quotes.write` scope, and deleting a quote that has no owner
- Duplicate collection item (409) and the 50-item limit
- A dedicated isolation test (isolation comes from one factory and one in-memory database per test)

## Test run output

Command, from the repository root:

```
dotnet test Day3/piece4-integration-tests/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
```

Result on 2026-12-27: 44 passed, 0 failed, 0 skipped. The build summary reported no warnings.

## Package vulnerability fix

Earlier builds showed NuGet warnings (NU1902, NU1903) for packages pulled in indirectly. `QuotesApi.csproj` now uses the same versions as Day 3 piece 3:

| Vulnerable package | Fix |
| --- | --- |
| `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 | `Microsoft.EntityFrameworkCore.Sqlite` 10.0.0 to 10.0.16 |
| `System.Security.Cryptography.Pkcs` 9.0.0 | `Microsoft.EntityFrameworkCore.Design` 10.0.0 to 10.0.16 |
| `Microsoft.Bcl.Cryptography` 10.0.2 | direct reference to 10.0.16 |

`dotnet list <project> package --vulnerable --include-transitive` reported no vulnerable packages for `QuotesApi` and `Quotes.Tests.Integration` (source: nuget.org, 2026-12-27).

This audit covers packages only, not the installed .NET runtime. The `Microsoft.Bcl.Cryptography` advisory also covers runtimes 10.0.0 to 10.0.15 (see [Day 2 piece 6](../../Day2/piece6/README.md)), so run the API on the 10.0.16 runtime or later. The development machine had 10.0.15.
