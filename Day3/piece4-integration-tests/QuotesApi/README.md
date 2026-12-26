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

The integration tests are in `../Quotes.Tests.Integration`. They start the API in
memory with their own signing key and an in-memory SQLite database, so they need
no user-secrets:

```powershell
cd ..\Quotes.Tests.Integration
dotnet test
```

[`../EXERCISE.md`](../EXERCISE.md) explains the approach, the coverage and the
latest result.

The domain tests for collections are in `Day2\piece3\Tests.Domain`.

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
| POST | `/api/auth/logout` | open | Revoke the token's whole family: `{"refresh_token":"..."}` |
| GET | `/api/quotes?page=1&size=10` | open | List quotes |
| GET | `/api/quotes/{id}` | open | Get a quote |
| POST | `/api/quotes` | policy `can-edit-quotes` | Create a quote: `{"author":"Test Author","text":"A test quote"}`; the owner is taken from the token |
| DELETE | `/api/quotes/{id}` | `can-edit-quotes`, then `can-delete-own-quote` | Delete a quote you created |
| GET | `/api/collections/{id}` | open | Get a collection with its `ownerId` and items |
| POST | `/api/collections` | `can-edit-quotes` | Create a collection: `{"name":"My Favorites"}`; returns `201` with a `Location` header |
| POST | `/api/collections/{id}/items` | `can-edit-quotes` and owner | Add an existing quote: `{"quoteId":1}` |
| DELETE | `/api/collections/{id}/items/{quoteId}` | `can-edit-quotes` and owner | Remove a quote from a collection without deleting the quote |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.

Deleting a quote through the quote endpoint does not update existing
collections, so a collection may retain an ID for a deleted quote.

## Collection ownership

The owner of a new collection always comes from the authenticated token. An
`ownerId` sent in the request body is ignored.

`OwnerId` is a string holding `issuer|subject`, for example `QuotesApi|1` for an
internal user. A subject is only unique within its issuer, so an internal user
and a Microsoft Entra user with the same subject are different owners. Owners are
compared as exact strings.

| Request on `/api/collections` | Result |
| --- | --- |
| create, add or remove with no token | 401 |
| create, add or remove without write permission | 403 |
| add or remove on someone else's collection | 403 |
| get, add or remove on a missing collection | 404 |

## Database migration: `MakeCollectionOwnerIdString`

This migration changes `Collections.OwnerId` from `INTEGER` to `TEXT`. The API
applies it automatically at startup.

- **Back up any database you care about before starting this version.**
- **Running it on a database that already holds collections has not been
  verified.** The tests only apply it to an empty database.
- Existing owner values are kept as text (`1`, `2`, ...). They match no
  `issuer|subject` key, so those collections can be read but no longer changed.
  There is no endpoint to reassign or delete them.
- Rolling back is lossy: `issuer|subject` keys cannot be turned back into numbers.

## Authorization

A bad or missing token gives `401`. A valid token that is not allowed gives `403`.

Write permission comes from either kind of token:

| Token | Claim that grants writing |
| --- | --- |
| Internal | `scope` = `quotes.write` |
| Microsoft Entra | `scp` containing `access_as_user` |

| Caller | `POST /api/quotes` | `DELETE` own quote | `DELETE` someone else's or an unowned quote |
| --- | --- | --- | --- |
| no token | 401 | 401 | 401 |
| token without write permission | 403 | 403 | 403 |
| token with write permission | 201 | 204 | 403 |

Internal users get their scopes from the `Users.Scopes` column (space-separated),
and the token carries one `scope` claim for each. Microsoft Entra users have no
row in `Users`; their permission comes from the token's `scp` claim. A missing
quote gives `404`, and quotes created before ownership was tracked have no owner,
so only the 403 applies to them.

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
| anything else, a missing, null or empty issuer, a malformed token, or no token | `InternalJwt` (this API's own HS256 key) |

The chosen scheme still checks the signature, audience and expiry, so a forged
`iss` can only send a token to a stricter checker. The `EntraId` settings
(`TenantId`, `ClientId`, `Audience`) are identifiers, not secrets, and the API
refuses to start if the tenant is not a GUID or the audience is empty. Log in to
Entra with `az login` and request a token with
`az account get-access-token --scope api://<client id>/.default`; see
[`../../piece1/EXERCISE.md`](../../piece1/EXERCISE.md) for the full steps and a real result.

**Test-only override:** the integration tests cannot sign tokens as Microsoft, so
the test project makes `EntraJwt` check an HMAC test key and skip the metadata
download. It lives only in `Quotes.Tests.Integration`; the API itself still
checks Microsoft's signature.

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
- Rotation is atomic: in one transaction, the old token is revoked only if
  `RevokedAt` is still null, and the replacement is saved. Only one request can
  rotate a given token.
- If a token that was already replaced is presented again, or a request loses the
  rotation to another one, it is treated as leaked: every token in that family is
  revoked, a `SECURITY` warning is logged (user and family ID only, never the
  token), and the caller must log in again. This includes a client that sends the
  same refresh token twice at once.
- Logout with any known token, including an already rotated one, revokes the
  whole family.

### Known limitations

These are open; this project is a learning exercise and is not claimed to be
production ready.

- Quote ownership uses the subject alone, while collection ownership uses
  `issuer|subject`. An internal and an Entra user with the same subject would
  share quote ownership.
- The open `GET /api/collections/{id}` returns `ownerId`, which holds the issuer
  (including the tenant ID for Entra users) and the subject. IDs are sequential,
  so collections can be listed one by one.
- Collections created before the migration can no longer be changed (see the
  migration section).
- Changing `Jwt:Issuer`, the Entra tenant, or the Entra app registration can stop
  existing owners matching.
- An access token stays valid until it expires (up to 15 minutes), even after
  logout or reuse detection, because it is not stored.
- There is no register endpoint; the first user comes from the startup seed.
- Expired refresh-token rows are not cleaned up.
- Run on the .NET 10.0.16 runtime or later. The package audit is clean, but it
  does not cover the runtime (see [`../EXERCISE.md`](../EXERCISE.md)).
