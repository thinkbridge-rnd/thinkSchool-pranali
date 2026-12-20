# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes.

## Run locally

Install the .NET 10 SDK, open a terminal in this directory, and run:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies
migrations to the SQLite database configured in `appsettings.json`. A fresh
checkout starts with an empty database; local database files are not included
in Git.

Complete the one-time [setup](#setup-one-time-in-development) first: the API
refuses to start without a signing key (`Jwt:Key`).

## Dependency injection

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories and `QuotesDbContext` are scoped to a request.
- `IClock` is a singleton. `SystemClock` supplies the UTC time used when adding
  an item to a collection.

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Run tests

From this directory:

```powershell
cd ..\Tests.Domain
dotnet test

cd ..\QuotesApi.Tests
dotnet test
```

`Tests.Domain` (36 tests) checks the Quote and Collection rules without the
API or a database. `QuotesApi.Tests` (27 tests) includes `AuthTests`, which
checks login, protected endpoints, expired tokens, refresh rotation, reuse
detection and its security log entry, concurrent rotation and logout. The tests use a test-only
signing key, not user-secrets. The recorded manual demonstrations are in the
[Piece 6 README](../README.md#manual-http-verification-powershell).

## Cancellation

Collection endpoints pass the request cancellation token through the service
and repository to EF Core. Request cancellation is propagated instead of
being handled as an unexpected server error. Startup migrations use the
application shutdown token.

## Endpoints

| Method | Path | Auth | Purpose |
| --- | --- | --- | --- |
| POST | `/api/auth/login` | open | Log in: `{"email":"you@example.com","password":"..."}` |
| POST | `/api/auth/refresh` | open | Swap a refresh token for a new pair: `{"refresh_token":"..."}` |
| POST | `/api/auth/logout` | open | Revoke a refresh token: `{"refresh_token":"..."}` |
| GET | `/api/quotes?page=1&size=10` | open | List quotes: `{"items":[...],"page":1,"size":10,"totalCount":...}` |
| GET | `/api/quotes/{id}` | open | Get a quote |
| POST | `/api/quotes` | **bearer token** | Create a quote through `Quote.Create` (`201 Created`): `{"author":"Test Author","text":"A test quote"}` |
| DELETE | `/api/quotes/{id}` | **bearer token** | Soft-delete a quote (sets `IsDeleted`; the row is kept) |
| GET | `/api/collections/{id}` | open | Get a collection with its items |
| POST | `/api/collections` | open | Create a collection: `{"name":"My Favorites","ownerId":1}` |
| POST | `/api/collections/{id}/items` | open | Add an existing quote: `{"quoteId":1}` |
| DELETE | `/api/collections/{id}/items/{quoteId}` | open | Remove a quote from a collection without deleting the quote |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.

Soft-deleting a quote through the quote endpoint does not update existing
collections, so a collection may retain an ID for a deleted quote. `OwnerId`
is stored as data and is not tied to the logged-in user; only quote `POST` and
`DELETE` require a token.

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
These are examples, not recorded evidence; the demonstrations that were
actually run, with their responses, are in the
[Piece 6 README](../README.md#manual-http-verification-powershell).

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
The recorded demonstration used the default 15-minute lifetime and waited for
it to pass. To test it without waiting 15 minutes, start the API with the
environment variable `Jwt__AccessTokenMinutes=1`, log in, wait about a minute,
and call a protected endpoint with that token.

### How refresh tokens behave

- Every login starts a new token family.
- Each refresh token works once. Using it revokes it (`RevokedAt`), records the
  hash of its replacement (`ReplacedByToken`), and returns a new pair in the
  same family.
- If a token that was already replaced is presented again, it is treated as
  leaked: every token in that family is revoked, a `SECURITY` warning with
  event ID 4001 is logged (user and family ID only, never the token), and the
  caller must log in again.
- Two requests that refresh the same token at the same time cannot both
  succeed. Rotation revokes the token with a conditional update inside a
  transaction, and the new token is saved only if that update changed the row.
  The losing request is treated as reuse: the family is revoked and it gets
  `401`.
- Logout revokes every token in the presented token's family, so logging out
  with an older, already-rotated token also ends the newer token. Logout always
  returns `204`, also for an unknown token. Presenting the last token after
  logout is rejected but is not treated as a leak.

### Known limits

- There is no register endpoint; the first user comes from the startup seed.
- An access token stays valid until it expires (up to 15 minutes), even after
  logout, because it is not stored.
- Expired refresh-token rows are not cleaned up.
- Collection endpoints are intentionally still open.
