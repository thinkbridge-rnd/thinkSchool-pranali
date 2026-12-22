# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes.

> **Day 3:** this version also accepts Microsoft Entra ID tokens next to its own JWTs.
> The Entra setup and a real `curl` with an Entra token are in
> [`../../piece1/EXERCISE.md`](../../piece1/EXERCISE.md). The authorization policies
> and the tests that show a 403 are in [`../EXERCISE.md`](../EXERCISE.md).

## Run locally

Install the .NET 10 SDK, open a terminal in this directory, and run:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies
migrations to the SQLite database configured in `appsettings.json`
(`Data Source=quotes.db`). A fresh checkout starts with an empty database; local
database files are not included in Git.

## Dependency injection

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories, `IAuthService` and `QuotesDbContext` are scoped to a request.
- `ITokenService` and `IClock` are singletons. `SystemClock` supplies the UTC time
  used when adding an item to a collection.

The collection service receives `IClock` through its constructor and passes
the time to the collection. A test can supply a fake clock with a fixed time.

## Cancellation

Collection endpoints pass the request cancellation token through the service
and repository to EF Core. Request cancellation is propagated instead of
being handled as an unexpected server error (`CancellationTests`). Startup
migrations use the application shutdown token.

## Endpoints

| Method | Path | Auth | Success | Purpose |
| --- | --- | --- | --- | --- |
| POST | `/api/auth/login` | open | 200 | Log in with email and password; returns tokens |
| POST | `/api/auth/refresh` | open | 200 | Exchange a refresh token for a new pair |
| POST | `/api/auth/logout` | open | 204 | Revoke the refresh token's whole family |
| GET | `/api/quotes?page=1&size=10` | open | 200 | List quotes, paged |
| GET | `/api/quotes/{id}` | open | 200 | Get one quote |
| POST | `/api/quotes` | `can-edit-quotes` (`scope` = `quotes.write`) | 201 | Create a quote; the owner comes from the token |
| DELETE | `/api/quotes/{id}` | `can-edit-quotes`, then `can-delete-own-quote` | 204 | Soft-delete a quote you created |
| GET | `/api/collections/{id}` | open | 200 | Get a collection and its items |
| POST | `/api/collections` | `can-edit-quotes` (`scope` = `quotes.write`) | 201 | Create a collection; the owner comes from the token |
| POST | `/api/collections/{id}/items` | `can-edit-quotes` + owner of the collection | 200 | Add an existing quote to the collection |
| DELETE | `/api/collections/{id}/items/{quoteId}` | `can-edit-quotes` + owner of the collection | 204 | Remove a quote from the collection (the quote itself is kept) |

There are no PUT or PATCH endpoints. `GET /api/quotes` requires both `page`
(1 or more) and `size` (1 to 100); otherwise it returns 400.

### Quote rules

Values are trimmed before they are checked.

- `author`: 1 to 200 characters.
- `text`: 1 to 1000 characters.

A quote that breaks a rule returns `400` with a ProblemDetails body whose
`errors` object names the field (`author` or `text`).

### Collection rules

- `name`: 3 to 80 characters after trimming.
- A collection holds at most 50 distinct quotes; adding a duplicate returns `409`.
- The owner is the user in the token. A request body field such as `ownerId` is
  ignored; it is not part of the create request any more.

Deleting a quote through the quote endpoint does not change existing
collections, so a collection may still list the ID of a deleted quote.

### Request and response examples

Create a quote (PowerShell; see "Try it" below for the full login flow):

```http
POST /api/quotes
Authorization: Bearer <access token with quotes.write>
Content-Type: application/json

{"author":"Test Author","text":"A test quote"}
```

```http
201 Created
Location: /api/quotes/1

{"id":1,"author":"Test Author","text":"A test quote", ...}
```

(The response body has more fields than shown; `...` marks them.)

List quotes:

```http
GET /api/quotes?page=1&size=10

200 OK
{"items":[ ... ],"page":1,"size":10,"totalCount":1}
```

Create a collection:

```http
POST /api/collections
Authorization: Bearer <access token with quotes.write>
Content-Type: application/json

{"name":"My Favorites"}
```

```http
201 Created
Location: /api/collections/1

{"id":1,"name":"My Favorites","ownerId":7,"items":[]}
```

`ownerId` in the response is the user from the token (here `7`).

Add an item, then remove it:

```http
POST /api/collections/1/items
Authorization: Bearer <owner's access token with quotes.write>
Content-Type: application/json

{"quoteId":1}

200 OK
{"id":1,"name":"My Favorites","ownerId":7,"items":[{"quoteId":1,"addedAt":"2026-12-22T10:00:00+00:00"}]}
```

```http
DELETE /api/collections/1/items/1
Authorization: Bearer <owner's access token with quotes.write>

204 No Content
```

Collection error codes: `400` for an invalid name or missing `quoteId`, `404`
when the collection, quote or item does not exist, `409` for a duplicate item,
a full collection (50 items) or a concurrent change.

## Authorization

A missing or bad token gives `401`. A valid token that is not allowed gives `403`.

| Caller | Create quote | Delete own quote | Delete someone else's or an unowned quote | Create collection | Add or remove item in own collection | Add or remove item in someone else's collection |
| --- | --- | --- | --- | --- | --- | --- |
| no token | 401 | 401 | 401 | 401 | 401 | 401 |
| token without `quotes.write` | 403 | 403 | 403 | 403 | 403 | 403 |
| token with `quotes.write` | 201 | 204 | 403 | 201 | 200 / 204 | 403 |

- Users get their scopes from the `Users.Scopes` column (space-separated); the
  token carries one `scope` claim for each.
- A missing quote or collection gives `404`. Quotes created before ownership
  was tracked have no owner, so only the 403 applies to them.
- Collection `GET` is open, as in the Day 2 baseline.
- Entra tokens follow the Option A rule below.

### Entra tokens (Option A)

An Entra token is accepted, and its `scp` values are copied into `scope` claims.
Only `quotes.write` in `scp` allows writes. `access_as_user` on its own is
read-only: an Entra token with only `access_as_user` gets `403` on writes. Entra
users have no row in `Users`, so their write access depends only on the `scp` value.

The test suite checks this with a test-only stand-in for the Entra signature check
(see `QuotesApi.Tests/QuotesApiFactory.cs`). No live Microsoft-issued token was
tested as part of this version.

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
| anything else, a malformed token, a token with no `iss`, or no token | `InternalJwt` (this API's own HS256 key) |

A token whose `iss` is missing or null goes to `InternalJwt`, which rejects it
with `401`. `NullIssuerTests` checks both cases (signed tokens with no `iss` and
with `"iss": null`) through
`POST /api/quotes` and checks the scheme choice directly.

The chosen scheme still checks the signature, audience and expiry, so a forged
`iss` can only send a token to a stricter checker. The `EntraId` settings
(`TenantId`, `ClientId`, `Audience`) are identifiers, not secrets. The API
refuses to start if `TenantId` is not a GUID or if `Audience` is empty. To get
an Entra token, run `az login` and then
`az account get-access-token --scope api://<client id>/.default`; see
[`../../piece1/EXERCISE.md`](../../piece1/EXERCISE.md) for the full steps.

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
  same family. The rotation is one conditional database update, so two requests
  with the same token cannot both succeed.
- If a token that was already replaced is presented again, it is treated as
  leaked: every token in that family is revoked, a `SECURITY` warning is logged
  (user and family ID only, never the token), and the caller must log in again.
- Logout revokes the whole family of the presented token, including any newer
  token rotated from it. Logging out with a token that was never rotated and then
  reusing it is rejected without the leak warning.

### Test instructions

There are two test projects. Neither uses user-secrets. The last full run had
**100 of 100 tests passing**: `QuotesApi.Tests` 67/67 and `Quotes.Tests.Unit` 33/33.
Both projects build with 0 errors and 0 warnings.

The Entra tests use a test-only stand-in for Microsoft's signature check. They do
not prove authentication against a live Microsoft tenant.

```powershell
# Integration tests: start the API in memory with a temporary SQLite file
cd QuotesApi.Tests
dotnet test

# Unit tests (xUnit, FluentAssertions, NSubstitute)
cd ..\Quotes.Tests.Unit
dotnet test
```

The domain tests for collections are in `Day2\piece3\Tests.Domain`.

### Known limits

- There is no register endpoint; the first user comes from the startup seed.
- An access token stays valid until it expires (up to 15 minutes), even after
  logout, because it is not stored.
- Expired refresh-token rows are not cleaned up.
- Quote deletion is a soft delete; the rows stay in the database.
- Entra signing is tested only with a test stand-in, not a live Microsoft token
  in the automated tests.
- Collection `GET` is open to anyone who knows the ID.
