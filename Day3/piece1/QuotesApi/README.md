# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes.

> **Day 3:** this version also accepts Microsoft Entra ID tokens next to its own JWTs.
> The Entra setup, the auth code, and a real `curl` with an Entra token are in
> [`../EXERCISE.md`](../EXERCISE.md).

## Run locally

Install the .NET 10 SDK, open a terminal in this directory, and run:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies
migrations to the SQLite database configured in `appsettings.json`. A fresh
checkout starts with an empty database; local database files are not included
in Git.

## Dependency injection

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories and `QuotesDbContext` are scoped to a request.
- `IClock` is a singleton. `SystemClock` supplies the UTC time used when adding
  an item to a collection.

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Run tests

Two automated test projects are in this piece, carried forward from Day 2:

- `QuotesApi.Tests`: 27 integration tests against the API in memory, covering
  authentication, refresh-token rotation, logout, quotes, collections and
  cancellation.
- `Tests.Domain`: 36 domain tests for `Quote` and `Collection`.

```powershell
dotnet test ../QuotesApi.Tests/QuotesApi.Tests.csproj
dotnet test ../Tests.Domain/Tests.Domain.csproj
```

On 2026-12-21 both passed (27/27 and 36/36). The Entra ID path has no automated
test; it is checked by hand as described in [`../EXERCISE.md`](../EXERCISE.md).

## Cancellation

Quote and collection endpoints pass the request cancellation token down to EF
Core (collections go through the service and repository layers). Request cancellation is propagated instead of
being handled as an unexpected server error. Startup migrations use the
application shutdown token.

## Endpoints

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| POST | `/api/auth/login` | open | Log in: `{"email":"you@example.com","password":"..."}` |
| POST | `/api/auth/refresh` | open | Swap a refresh token for a new pair: `{"refresh_token":"..."}` |
| POST | `/api/auth/logout` | open | Revoke the refresh token's whole family: `{"refresh_token":"..."}` |
| GET | `/api/quotes?page=1&size=10` | open | List quotes, paged: `{"items":[...],"page":1,"size":10,"totalCount":N}`. `size` must be 1 to 100. |
| GET | `/api/quotes/{id}` | open | Get a quote |
| POST | `/api/quotes` | **bearer token** | Create a quote: `{"author":"Test Author","text":"A test quote"}` |
| DELETE | `/api/quotes/{id}` | **bearer token** | Soft-delete a quote: it is hidden from the quote endpoints but kept in the database |
| POST | `/api/collections` | open | Create a collection: `{"name":"My Favorites","ownerId":1}` |
| GET | `/api/collections/{id}` | open | Get a collection |
| POST | `/api/collections/{id}/items` | open | Add an existing quote: `{"quoteId":1}` |
| DELETE | `/api/collections/{id}/items/{quoteId}` | open | Remove a quote from a collection without deleting the quote |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.
A quote's author must contain 1 to 200 characters and its text 1 to 1000 (both
after trimming). Invalid values get a `400` validation response.

Deleting a quote is a soft delete: the row stays in the database with
`IsDeleted` set, and `GET /api/quotes/{id}` returns `404` for it. Existing
collections are not updated, so a collection may still hold the ID of a deleted
quote. `OwnerId` is stored as data and is not tied to the logged-in user; only
quote `POST` and `DELETE` require a token.

## Authentication

Users log in with an email and password and receive a short-lived access token
(a JWT) and a long-lived refresh token.

| Token | Lifetime | Stored |
| --- | --- | --- |
| Access token (JWT, HS256) | 15 minutes (`Jwt:AccessTokenMinutes`) | Not stored; checked by its signature |
| Refresh token | 7 days (`Jwt:RefreshTokenDays`) | Server-side, as a SHA-256 hash only |

Passwords are hashed with BCrypt (`BCrypt.Net-Next`). The access token is
validated for signature, issuer, audience and expiry, with no clock grace
period.

### Two kinds of token (Day 3)

The API accepts its own JWT and a Microsoft Entra ID JWT. A default policy
scheme, `DynamicAuth`, reads the bearer token without validating it and looks at
the `iss` claim:

| Issuer starts with | Goes to |
| --- | --- |
| `https://login.microsoftonline.com/` or `https://sts.windows.net/` | `EntraJwt` (Microsoft public keys, your tenant, your audience) |
| anything else, a malformed token, a token with no `iss` (or a `null` one), or no token | `InternalJwt` (this API's own HS256 key) |

The chosen scheme still checks the signature, audience and expiry, so a forged
`iss` can only send a token to a stricter checker. The `EntraId` settings
(`TenantId`, `ClientId`, `Audience`) are identifiers, not secrets, and the API
refuses to start if the tenant is not a GUID or the audience is empty. Log in to
Entra with `az login` and request a token with
`az account get-access-token --scope api://<client id>/.default`; see
[`../EXERCISE.md`](../EXERCISE.md) for the full steps and a real result.

### Setup (one time, in Development)

The signing key and the first user are never committed. Store them in
user-secrets from this directory. The key must be at least 32 bytes.

```powershell
dotnet user-secrets set "Jwt:Key" "<a random string of at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "choose-your-own-password"
```

On startup the API creates the `Seed:Email` user if it does not exist yet.
Outside Development, supply the same values as environment variables:
`Jwt__Key`, `Seed__Email`, `Seed__Password`. The API refuses to start if the key
is shorter than 32 bytes or if `Jwt:Issuer` or `Jwt:Audience` is empty. Always
start it from this directory so `appsettings.json` is found.

### Try it (PowerShell)

JSON is piped in through standard input because PowerShell mangles quotes
passed to `curl.exe`. Start the API first with `dotnet run --launch-profile http`.

```powershell
$base = "http://localhost:5183"

# 1. No token: 401 with "WWW-Authenticate: Bearer"
'{"author":"Bob","text":"Hello"}' | curl.exe -i -X POST "$base/api/quotes" -H "Content-Type: application/json" --data-binary '@-'

# 2. Log in and keep the tokens
$login = '{"email":"you@example.com","password":"choose-your-own-password"}' | curl.exe -s -X POST "$base/api/auth/login" -H "Content-Type: application/json" --data-binary '@-'
$tokens = $login | ConvertFrom-Json
$tokens.expires_in   # 900 seconds

# 3. Valid token: 201 Created
'{"author":"Bob","text":"Hello"}' | curl.exe -i -X POST "$base/api/quotes" -H "Content-Type: application/json" -H "Authorization: Bearer $($tokens.access_token)" --data-binary '@-'

# 4. Rotate: returns a new pair; the old refresh token is now revoked
$next = (@{ refresh_token = $tokens.refresh_token } | ConvertTo-Json) | curl.exe -s -X POST "$base/api/auth/refresh" -H "Content-Type: application/json" --data-binary '@-' | ConvertFrom-Json

# 5. Reuse the OLD refresh token: 401, and the whole token family is revoked
(@{ refresh_token = $tokens.refresh_token } | ConvertTo-Json) | curl.exe -i -X POST "$base/api/auth/refresh" -H "Content-Type: application/json" --data-binary '@-'

# 6. The new token is now revoked too: 401
(@{ refresh_token = $next.refresh_token } | ConvertTo-Json) | curl.exe -i -X POST "$base/api/auth/refresh" -H "Content-Type: application/json" --data-binary '@-'
```

An expired access token returns `401` with
`WWW-Authenticate: Bearer error="invalid_token", error_description="The token expired at '...'"`.
To test it without waiting 15 minutes, start the API with the environment
variable `Jwt__AccessTokenMinutes=1`, log in, wait about a minute, and call a
protected endpoint with that token.

### How refresh tokens behave

- Every login starts a new token family.
- Each refresh token works once. Using it revokes it (`RevokedAt`), records the
  hash of its replacement (`ReplacedByToken`), and returns a new pair in the
  same family.
- If a token that was already replaced is presented again, it is treated as
  leaked: every token in that family is revoked, a `SECURITY` warning is logged
  (user and family ID only, never the token), and the caller must log in again.
- Two refresh requests that use the same token at the same moment cannot both
  succeed. The rotation update is conditional, and the request that loses is
  treated as reuse, so the whole family is revoked.
- Logout revokes the whole family of the presented refresh token, so a newer
  token rotated from it stops working too. Presenting a token after logout is
  rejected but is not treated as a leak.

### Known limits

- There is no register endpoint; the first user comes from the startup seed.
- An access token stays valid until it expires (up to 15 minutes), even after
  logout, because it is not stored.
- Expired refresh-token rows are not cleaned up.
- Collection endpoints are intentionally still open.
