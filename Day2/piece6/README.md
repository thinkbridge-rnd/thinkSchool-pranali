# Day 2, Piece 6: JWT Authentication

## Objective

Protect the quote endpoints that change data with JSON Web Tokens (JWT):

- Users log in with an email and password and receive a short-lived access
  token (a JWT) and a refresh token.
- `POST /api/quotes` and `DELETE /api/quotes/{id}` require a valid access
  token.
- `GET /api/quotes` and `GET /api/quotes/{id}` stay public.
- Refresh tokens rotate on every use. Reusing an old refresh token revokes its
  whole token family. Logout revokes the refresh token.

The rest of the API (rich `Quote` model, soft delete, collections, pagination,
error handling, cancellation) comes from the earlier Day 2 pieces; see
[Builds on Piece 4](#builds-on-piece-4).

## How authentication works

1. `POST /api/auth/login` checks the email and password and returns an access
   token and a refresh token.
2. The client sends the access token in an `Authorization: Bearer <access token>`
   header on protected requests.
3. The JwtBearer middleware validates the token on every request. A missing,
   invalid or expired token gets `401 Unauthorized` with a `WWW-Authenticate`
   header.
4. When the access token expires, the client calls `POST /api/auth/refresh`
   with its refresh token to get a new pair, or logs in again.

| Token | Lifetime | Stored |
| --- | --- | --- |
| Access token (JWT, HS256) | 15 minutes (`Jwt:AccessTokenMinutes`) | Not stored; checked by its signature |
| Refresh token | 7 days (`Jwt:RefreshTokenDays`) | Server-side, as a SHA-256 hash only |

The access token carries the claims `sub` (user ID), `email` and `jti` (a
unique token ID). Passwords are stored as BCrypt hashes (`BCrypt.Net-Next`).

## Login endpoint

[Extensions/AuthEndpointExtensions.cs](QuotesApi/Extensions/AuthEndpointExtensions.cs#L15-L50),
lines 15-50. The route group `/api/auth` is created on line 13.

| Item | Value |
| --- | --- |
| Method and route | `POST /api/auth/login` (open, no token needed) |
| Request body | `{"email":"<seed-email>","password":"<seed-password>"}` |
| Success | `200 OK` with `{"access_token":"<JWT>","refresh_token":"<random token>","expires_in":900}` |
| Wrong email or wrong password | `401` with a problem response titled `Invalid email or password.`, the same for both, so emails cannot be discovered |
| Empty or too-long email (over 254) or password (over 128) | `400` validation problem with an `email` or `password` error |

```csharp
// POST: /api/auth/login
group.MapPost("/login", async (
    LoginRequest request,
    IAuthService authService,
    CancellationToken cancellationToken) =>
{
    var errors = new Dictionary<string, string[]>();

    if (string.IsNullOrWhiteSpace(request.Email) ||
        request.Email.Length > MaxEmailLength)
    {
        errors["email"] = ["Email is required."];
    }

    if (string.IsNullOrEmpty(request.Password) ||
        request.Password.Length > MaxPasswordLength)
    {
        errors["password"] = ["Password is required."];
    }

    if (errors.Count > 0)
        return Results.ValidationProblem(errors);

    var tokens = await authService.LoginAsync(
        request.Email, request.Password, cancellationToken);

    // Same answer for a wrong email and a wrong password, so emails can't be discovered.
    if (tokens is null)
    {
        return Results.Problem(
            title: "Invalid email or password.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    return Results.Ok(ToResponse(tokens));
});
```

The password is checked in `AuthService.LoginAsync`
([Services/AuthService.cs](QuotesApi/Services/AuthService.cs#L24-L47)). The
email is normalised, so it is case-insensitive. When the email is unknown,
BCrypt still runs against a dummy hash, so an unknown email takes as long as a
wrong password:

```csharp
var user = await users.GetByEmailAsync(
    User.NormalizeEmail(email), cancellationToken);

var passwordMatches = BCryptNet.Verify(
    password, user?.PasswordHash ?? DummyHash);

if (user is null || !passwordMatches)
{
    logger.LogWarning("Failed login attempt");
    return null;
}
```

## JWT configuration

The settings are bound from the `Jwt` section
([Services/JwtSettings.cs](QuotesApi/Services/JwtSettings.cs)) and checked at
startup in
[Extensions/InfrastructureExtensions.cs](QuotesApi/Extensions/InfrastructureExtensions.cs#L33-L66).

| Setting | Value | Where it is set |
| --- | --- | --- |
| `Jwt:Key` | Signing key, at least 32 bytes (256 bits) | user-secrets in Development, or the `Jwt__Key` environment variable. Never in `appsettings.json` |
| `Jwt:Issuer` | `QuotesApi` | `appsettings.json` |
| `Jwt:Audience` | `QuotesApiClients` | `appsettings.json` |
| `Jwt:AccessTokenMinutes` | `15` | `appsettings.json` |
| `Jwt:RefreshTokenDays` | `7` | `appsettings.json` |
| `Seed:Email`, `Seed:Password` | The first user, created at startup if it does not exist | user-secrets, or `Seed__Email` / `Seed__Password` |

The API refuses to start if the key is shorter than 32 bytes or if the issuer
or audience is empty (`ValidateOnStart`). The token is validated for its
signature, issuer, audience and expiry. Only HS256 is accepted, and
`ClockSkew` is zero, so an expired token is rejected right away.

One-time setup, from `Day2\piece6\QuotesApi`. Choose your own values; the
secrets are stored in your Windows profile, outside the repository:

```powershell
dotnet user-secrets set "Jwt:Key" "<a random string of at least 32 characters>"
dotnet user-secrets set "Seed:Email" "<seed-email>"
dotnet user-secrets set "Seed:Password" "<seed-password>"
```

The seed runs only at startup, so set the seed values before starting the API.

## Protected and public endpoints

[Extensions/QuoteEndpointExtensions.cs](QuotesApi/Extensions/QuoteEndpointExtensions.cs):

| Method | Path | Auth | Success |
| --- | --- | --- | --- |
| GET | `/api/quotes?page=1&size=10` | open | `200 OK`, a page of quotes with `totalCount` |
| GET | `/api/quotes/{id}` | open | `200 OK`, or `404` if missing or soft-deleted |
| POST | `/api/quotes` | **bearer token** | `201 Created`, `Location: /api/quotes/{id}`, the new quote |
| DELETE | `/api/quotes/{id}` | **bearer token** | `204 No Content` (soft delete) |

The two protected routes end with `.RequireAuthorization()` (lines 60 and 88):

```csharp
    return Results.Created(
        $"/api/quotes/{created.Id}", created);
}).RequireAuthorization();
```

```csharp
    return deleted
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization();
```

`RequireAuthorization()` uses the default policy, which requires an
authenticated user. Any access token that passes validation is accepted; the
endpoint does not look the user up in the database. The login, refresh and
logout endpoints and the collection endpoints are open; see the
[API README](QuotesApi/README.md#endpoints).

## Builds on Piece 4

Piece 6 was first built from an early copy of Piece 3. The accepted Day 2
Piece 4 work was carried in, keeping all the authentication code:

- **Rich `Quote` model:** `Quote.Create` validates author (1-200 characters)
  and text (1-1000 characters), and an invalid request gets `400` with both
  errors.
- **Soft delete:** `DELETE` sets `IsDeleted`, and a global query filter hides
  deleted quotes from every query. The `AddQuoteIsDeleted` migration is
  included, and the model snapshot was merged so it covers both the
  `IsDeleted` column and the user and refresh-token tables.
- **Pagination, bad requests and collections:** paged list with `totalCount`,
  `400` instead of `500` for malformed JSON, and the Piece 3 collection
  improvements.
- **Packages:** EF Core 10.0.16.
- **Tests:** the `Tests.Domain` and `QuotesApi.Tests` projects. Two test-only
  changes were needed for authentication: `CancellationTests` supplies a
  test-only signing key through in-memory configuration, so the tests do not
  depend on user-secrets, and `ClockAndLifetimeTests` registers routing
  services, which `AddAuthorization` needs.

## Package vulnerability fix (NU1903)

`JwtBearer` 10.0.15 brings in `Microsoft.Bcl.Cryptography` 10.0.2 through
`Microsoft.IdentityModel.Tokens` 8.19.2. That version is affected by
[GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
(high; denial of service when validating crafted JSON or CBOR). The newest
IdentityModel and JwtBearer packages still depend on 10.0.2, so
`QuotesApi.csproj` references the patched `Microsoft.Bcl.Cryptography` 10.0.16
directly. The vulnerability audit now reports no vulnerable packages in all
three projects.

The same advisory also covers the .NET runtime 10.0.0-10.0.15, including
`System.Text.Json`, which ASP.NET Core uses to read request bodies. The package
reference does not fix that part: the machine running the API needs the .NET
10.0.16 runtime or later. The development machine used for this piece still
has runtime 10.0.15; the runtime update was deliberately not completed.

## Project structure

```
Day2/piece6/
├── README.md
├── QuotesApi/
│   ├── Models/          Quote, Collection, CollectionItem, User, RefreshToken
│   ├── Data/            QuotesDbContext (query filter, users, refresh tokens)
│   ├── Repositories/    Quote, Collection, User and RefreshToken repositories
│   ├── Services/        AuthService, TokenService, TokenHasher, JwtSettings,
│   │                    CollectionService, IClock, SystemClock
│   ├── Extensions/      Auth, quote and collection endpoints, DI and JWT setup
│   ├── Middleware/      ExceptionMiddleware (400 / 500 ProblemDetails)
│   ├── DTOs/            Login, refresh and token DTOs, quote and collection DTOs
│   └── Migrations/      InitialCreate, AddCollections, AddQuoteIsDeleted,
│                        AddUsers, AddRefreshTokens
├── Tests.Domain/        QuoteTests, CollectionTests (no API, no database)
└── QuotesApi.Tests/     Auth, API, repository, middleware and cancellation tests
```

## Build and run

With the .NET 10 SDK installed, and after the one-time setup in
[JWT configuration](#jwt-configuration):

```powershell
cd Day2\piece6\QuotesApi
dotnet build
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. Startup applies the five
migrations to the local SQLite file `quotes.db`, which is not in Git, and
creates the seed user if it does not exist.

## Manual HTTP Verification (PowerShell)

This section records the three authentication demonstrations that were
actually run against the running API on 20 December 2026. All three passed.
The seed email, seed password and access token are not shown.

### Environment

| Item | Value |
| --- | --- |
| Application | ASP.NET Core Minimal API, .NET 10 |
| Base URL | `http://localhost:5183` (`http` launch profile) |
| Testing tool | PowerShell with `curl.exe` |
| Access-token lifetime | The default 15 minutes (`expires_in` = 900); not shortened |
| Seed user | Configured through user-secrets (values not shown) |

### Setup

The request bodies were written to files, because PowerShell can break JSON
typed directly into `curl.exe` arguments:

```powershell
$base = "http://localhost:5183"
'{"author":"Test Author","text":"Test quote for the JWT demo"}' | Set-Content -Encoding ascii "$env:TEMP\quote.json"
@{ email = "<seed-email>"; password = "<seed-password>" } | ConvertTo-Json | Set-Content -Encoding ascii "$env:TEMP\login.json"

$tokens = curl.exe -s -X POST "$base/api/auth/login" -H "Content-Type: application/json" --data-binary "@$env:TEMP\login.json" | ConvertFrom-Json
$tokens.expires_in
[bool]$tokens.access_token
```

Login succeeded: `expires_in` returned `900` and `[bool]$tokens.access_token`
returned `True`.

### Results

| Demo | Scenario | Request | Expected | Actual | Result |
| --- | --- | --- | --- | --- | --- |
| 1 | Create a quote without an access token | `POST /api/quotes` | `401` with `WWW-Authenticate: Bearer` | `401` with `WWW-Authenticate: Bearer` | Passed |
| 2 | Create a quote with a valid access token | `POST /api/quotes` | `201 Created` | `201 Created`, `Location: /api/quotes/1` | Passed |
| 3 | Create a quote with an expired access token | `POST /api/quotes` | `401` with `error="invalid_token"` | `401` with `error="invalid_token"` and "The token expired at ..." | Passed |

### Demo 1: no access token

```powershell
curl.exe -i -X POST "$base/api/quotes" -H "Content-Type: application/json" --data-binary "@$env:TEMP\quote.json"
```

```
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Sun, 20 Dec 2026 10:26:19 GMT
Server: Kestrel
WWW-Authenticate: Bearer
```

### Demo 2: valid access token

```powershell
curl.exe -i -X POST "$base/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $($tokens.access_token)" --data-binary "@$env:TEMP\quote.json"
```

```
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Sun, 20 Dec 2026 10:26:31 GMT
Server: Kestrel
Location: /api/quotes/1
Transfer-Encoding: chunked

{"id":1,"author":"Test Author","text":"Test quote for the JWT demo","isDeleted":false}
```

The protected POST returns `201 Created`, not `200 OK`, with a `Location`
header pointing at the new quote.

### Demo 3: expired access token

The access token from the same login was kept, and the request was sent after
its real 15-minute lifetime had passed:

```powershell
$expired = $tokens.access_token
# ...waited more than 15 minutes...
curl.exe -i -X POST "$base/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $expired" --data-binary "@$env:TEMP\quote.json"
```

```
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Sun, 20 Dec 2026 10:42:14 GMT
Server: Kestrel
WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at '12/20/2026 10:40:42'"
```

The token expired at 10:40:42 UTC, 15 minutes after it was issued (just before
Demo 1 at 10:26:19). The request at 10:42:14 was rejected. Both `401`
responses have an empty body; the reason is in the `WWW-Authenticate` header.

### Summary

The manual demonstrations confirmed, against the running API:

- a protected endpoint without a token returns `401` with
  `WWW-Authenticate: Bearer`;
- a valid access token from `POST /api/auth/login` lets the client create a
  quote, returning `201 Created`;
- an expired access token returns `401` with `error="invalid_token"` and the
  expiry time in `WWW-Authenticate`.

Refresh, reuse detection and logout were not part of this manual run; they are
covered by the automated `AuthTests` below.

## Tests

Run each project from `Day2\piece6`:

```powershell
cd Tests.Domain
dotnet test

cd ..\QuotesApi.Tests
dotnet test
```

### QuotesApi.Tests (25 tests)

| Test class | Tests | Checks |
| --- | --- | --- |
| `AuthTests` | 11 | Login, protected endpoints, expired tokens, refresh, reuse detection and logout (below) |
| `SoftDeleteQueryFilterTests` | 1 | The global query filter hides soft-deleted quotes |
| `QuoteListAndErrorTests` | 2 | Paging with `CountAsync`; a bad request becomes `400` |
| `CollectionImprovementTests` | 2 | An invalid owner saves nothing; reading a collection back |
| `ClockAndLifetimeTests` | 2 | Service lifetimes; the fake clock's time is stored |
| `CancellationTests` | 5 | Cancelling create, add item and remove item; the middleware passes cancellation on and still returns `500` for real errors |
| `EfCoreCancellationTests` | 2 | EF Core receives the request token and stops before running the command |

[AuthTests](QuotesApi.Tests/AuthTests.cs) sends real HTTP requests through the
API with `WebApplicationFactory`. Each test gets its own in-memory SQLite
database, a test-only signing key and a test seed user from in-memory
configuration (no user-secrets), and a fake clock for issuing tokens. Token
validation still uses the real time.

| Test | Checks |
| --- | --- |
| `LoginWithValidCredentialsReturnsTokenPair` | `200`; a three-part JWT, a refresh token and `expires_in` of 900 |
| `WrongPasswordAndUnknownEmailGetTheSame401` (2 cases) | Both return `401` with the same `Invalid email or password.` message |
| `LoginEmailIsCaseInsensitive` | The email works in a different letter case |
| `CreatingOrDeletingQuoteWithoutTokenReturns401` | `POST` and `DELETE` without a token return `401` with `WWW-Authenticate: Bearer` |
| `ValidTokenCanCreateAndDeleteWhileReadsStayPublic` | With a token, `POST` returns `201` and `DELETE` `204`; both `GET` routes return `200` without a token |
| `ExpiredAccessTokenReturns401WithInvalidTokenHeader` | A token issued 20 minutes ago returns `401` with `error="invalid_token"` and "expired" |
| `RefreshReturnsNewWorkingTokenPair` | Refresh returns a different refresh token and a working access token |
| `ReusingRotatedRefreshTokenIsRejectedAndRevokesWholeFamily` | Reusing the old refresh token returns `401`, the new one is then rejected too, and both are revoked in the database |
| `LogoutRevokesRefreshToken` | Logout returns `204`, and the refresh token no longer works |
| `RefreshTokenWorksUntilItsSevenDaysAreUp` | Works one second before 7 days; rejected at 7 days |

### Tests.Domain (36 tests, no API and no database)

- [QuoteTests](Tests.Domain/QuoteTests.cs), 23 tests: the `Quote.Create`
  length and trimming rules, both errors together, and soft delete.
- [CollectionTests](Tests.Domain/CollectionTests.cs), 13 tests: the Collection
  rules, each checked with its error message.

### Results

| Project | Total | Passed | Failed | Skipped |
| --- | --- | --- | --- | --- |
| Tests.Domain | 36 | 36 | 0 | 0 |
| QuotesApi.Tests | 25 | 25 | 0 | 0 |

`QuotesApi.Tests` also passes with no user-secrets available.

## Known limits

See [Known limits](QuotesApi/README.md#known-limits) in the API README: there
is no register endpoint, an access token stays valid until it expires even
after logout, two simultaneous refreshes with the same token could both
succeed, expired refresh-token rows are not cleaned up, and the collection
endpoints are still open.
