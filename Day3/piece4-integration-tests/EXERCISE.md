# Day 3 exercise: integration tests with WebApplicationFactory

## What was built

- Test project `Quotes.Tests.Integration` using `Microsoft.AspNetCore.Mvc.Testing`, xUnit, and FluentAssertions 7.x.
- `QuotesApiFactory` starts the real API in memory through `WebApplicationFactory<Program>`.
  - The database is an in-memory SQLite database. The factory replaces the connection string, which the API's own `AddDbContext` reads. The connection stays open for the life of the factory, so the migrated tables remain available to the test.
  - `IClock` is replaced with `FakeClock`, which the test controls.
  - The host runs in the `Testing` environment, so the developer's user-secrets (loaded only in `Development`) do not affect the tests.
  - Routing, authentication, JWT validation, authorization policies, validation, and EF Core migrations are all the real code.
- Isolation: each test creates its own `QuotesApiFactory`, so it gets its own database (a new GUID name), its own clock, and its own `HttpClient`. No test shares state with another.
- `Support/ApiTestHelpers.cs` holds shared steps: create a quote through the API, log in as the seed user, and check a validation ProblemDetails response.
- 26 integration tests in total.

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

## Write access: Microsoft Entra users

The copied API now matches Day 3 piece 2 on `main` (PR #2): the `can-edit-quotes` policy accepts an internal token with `scope: quotes.write`, or a Microsoft Entra token with `scp: access_as_user` (`Policies.HasWriteAccess`). The Entra-style test signs its token with the test key, so it checks the policy, not Microsoft's signature validation.

## Known existing issue: collection endpoints have no authorization

The collection endpoints (`POST /api/collections`, `POST /api/collections/{id}/items`, `DELETE /api/collections/{id}/items/{quoteId}`) do not require a token, and `ownerId` is taken from the request body. Anyone can create a collection for any owner and change any collection. This existed before this piece and is not part of this exercise, so the behavior was left unchanged. The tests call these endpoints the way the API works today. A fix would add `RequireAuthorization` and take the owner from the token.

## Not covered

- Reusing a rotated refresh token (revoking the whole chain); covered by the Day 3 piece 2 tests
- `DELETE` without the `quotes.write` scope, and deleting a quote that has no owner
- Duplicate collection item (409) and the 50-item limit
- A dedicated isolation test (isolation comes from one factory and one in-memory database per test)

## Test run output

Command, from the repository root:

```
dotnet test Day3/piece4-integration-tests/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
```

Result on 2026-12-15: 26 passed, 0 failed, 0 skipped.

The build shows NuGet vulnerability warnings (NU1902, NU1903) for packages the API pulls in indirectly: `Microsoft.Bcl.Cryptography` 10.0.2, `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 and `System.Security.Cryptography.Pkcs` 9.0.0. They were there before this piece and are not caused by the tests.
