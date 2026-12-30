# Quotes API

A .NET 10 Minimal API for managing quotes and collections of quotes. Creating a quote also
publishes a `QuoteCreated` event to an Azure Service Bus topic, through a transactional outbox.

## Transactional outbox

Saving the quote and publishing the event are writes to two systems, so they cannot be one
transaction. Instead:

1. `POST /api/quotes` saves the quote and an `OutboxMessages` row, holding the event, in **one
   database transaction**: both are committed or neither. The request never calls Service Bus.
2. A background relay (`OutboxRelayWorker`, running `OutboxRelay`) looks for pending rows every
   2 seconds, publishes them to the topic, oldest first, and then marks each one sent.
3. **Retries are automatic.** A row whose publish fails stays pending and is tried again on the
   next look, for as long as it takes.
4. **Crash recovery needs no extra step.** A row is pending until it is marked sent, so after a
   restart it is found and published again.

**Run one instance of the app.** Two relays on one database would both publish the same rows.

Delivery is **at-least-once, not exactly-once**. An event can be published more than once, for
example when the app stops after publishing but before marking the row sent. Every copy has the
same `EventId`, created once and used as the Service Bus `MessageId`.

Two subscriptions, `notifications` and `audit`, are consumed by background workers in this app.
Each records the messages it has processed and skips repeats. A notification can still be sent
twice if the app stops between sending and recording it, or if two consumers handle copies at the
same moment. The notification is only written to the log.

The [piece README](../README.md) has the failure cases and shows how to inspect the tables, and
[EXERCISE.md](../EXERCISE.md) describes the tested crash scenario.

## Run locally

You need the .NET 10 SDK. Publishing and consuming also need the Azure CLI, signed in with
`az login`, and the **Azure Service Bus Data Sender** and **Data Receiver** roles on the namespace
set in `appsettings.json`. The topic needs the subscriptions `notifications` and `audit`.

Set the [user secrets](#setup-one-time-in-development) once, then run this from this directory:

```powershell
dotnet run --launch-profile http
```

The API listens at `http://localhost:5183`. On startup, EF Core applies migrations to the SQLite
database configured in `appsettings.json`. A fresh checkout starts with an empty database; local
database files are not included in Git.

## Dependency injection

- `ICollectionService` is transient: each resolution creates a new service.
- The repositories, `QuotesDbContext`, `OutboxRelay` and the two message handlers are scoped: one
  per request, relay pass or message.
- `IClock` and the event publisher are singletons. `SystemClock` supplies the UTC time; tests
  replace it with a clock they control.
- The relay worker and the two subscription workers are hosted services.

## Run tests

From `Day20/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

The tests use temporary SQLite files and a fake publisher, so they need no Azure and no
user secrets.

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
| GET | `/api/quotes?page=1&size=10` | open | List quotes |
| GET | `/api/quotes/{id}` | open | Get a quote |
| POST | `/api/quotes` | policy `can-edit-quotes` (`scope` = `quotes.write`) | Create a quote: `{"author":"Test Author","text":"A test quote"}`; the owner is taken from the token |
| DELETE | `/api/quotes/{id}` | `can-edit-quotes`, then `can-delete-own-quote` | Delete a quote you created |
| POST | `/api/collections` | `can-edit-quotes` | Create a collection: `{"name":"My Favorites","ownerId":1}` |
| POST | `/api/collections/{id}/items` | `can-edit-quotes` | Add an existing quote: `{"quoteId":1}` |
| DELETE | `/api/collections/{id}/items/{quoteId}` | `can-edit-quotes` | Remove a quote from a collection without deleting the quote |

Use the IDs returned by the API in subsequent requests. A collection name must
contain 3 to 80 characters; a collection can hold up to 50 distinct quotes.

Deleting a quote through the quote endpoint does not update existing
collections, so a collection may retain an ID for a deleted quote. `OwnerId`
is stored as data and is not tied to the logged-in user, so any caller allowed to write can change
any collection. All `POST` and `DELETE` requests under `/api/quotes` and `/api/collections` need the
write permission, and deleting a quote also needs it to be yours (see the Authorization section).

## Authorization

A bad or missing token gives `401`. A valid token that is not allowed gives `403`.

| Caller | `POST /api/quotes` | `DELETE` own quote | `DELETE` someone else's or an unowned quote |
| --- | --- | --- | --- |
| no token | 401 | 401 | 401 |
| token without `quotes.write` | 403 | 403 | 403 |
| token with `quotes.write` | 201 | 204 | 403 |

Users get their scopes from the `Users.Scopes` column (space-separated), and the
token carries one `scope` claim for each. A Microsoft Entra token can write only if it carries the
application role `Quotes.Write` (`EntraId:ServiceWriteRole`); a delegated `scp` scope is not
accepted.

A missing quote gives `404`, and quotes created
before ownership was tracked have no owner, so only the 403 applies to them.

## Authentication

Users log in with an email and password and receive a short-lived access token
(a JWT) and a long-lived refresh token.

| Token | Lifetime | Stored |
| --- | --- | --- |
| Access token (JWT, HS256) | 15 minutes (`Jwt:AccessTokenLifetime`) | Not stored; checked by its signature |
| Refresh token | 7 days (`Jwt:RefreshTokenLifetime`) | Server-side, as a SHA-256 hash only |

Passwords are hashed with BCrypt (`BCrypt.Net-Next`). The access token is
validated for signature, issuer, audience and expiry, with no clock grace
period.

### Two kinds of token

The API accepts its own JWT and a Microsoft Entra ID JWT. A default policy
scheme, `DynamicAuth`, reads the bearer token without validating it and looks at
the `iss` claim:

| Issuer starts with | Goes to |
| --- | --- |
| `https://login.microsoftonline.com/` or `https://sts.windows.net/` | `EntraJwt` (Microsoft public keys, your tenant, your audience) |
| anything else, a malformed token, or no token | `InternalJwt` (this API's own HS256 key) |

The chosen scheme still checks the signature, audience and expiry, so a forged
`iss` can only send a token to a stricter checker. The `EntraId` settings
(`TenantId`, `ClientId`, `Audience`) are identifiers, not secrets, and the API
refuses to start if the tenant is not a GUID or the audience is empty. Log in to
Entra with `az login` and request a token with
`az account get-access-token --scope api://<client id>/.default`.

### Setup (one time, in Development)

The signing key and the first user are never committed. Store them in
user-secrets from this directory. The key must be at least 32 bytes.

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<a random string of at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "choose-your-own-password"
```

On startup the API creates the `Seed:Email` user if it does not exist yet.
Outside Development, supply the same values as environment variables:
`Jwt__SigningKey`, `Seed__Email`, `Seed__Password`. The API refuses to start if the key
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
variable `Jwt__AccessTokenLifetime=00:01:00`, log in, wait about a minute, and call a
protected endpoint with that token.

### How refresh tokens behave

- Every login starts a new token family.
- Each refresh token works once. Using it revokes it (`RevokedAt`), records the
  hash of its replacement (`ReplacedByToken`), and returns a new pair in the
  same family.
- If a token that was already replaced is presented again, it is treated as
  leaked: every token in that family is revoked, a `SECURITY` warning is logged
  (user and family ID only, never the token), and the caller must log in again.
- Logout revokes the presented refresh token. A logged-out token that is reused
  is rejected but is not treated as a leak.

### Known limits

- There is no register endpoint; the first user comes from the startup seed.
- An access token stays valid until it expires (up to 15 minutes), even after
  logout, because it is not stored.
- Two refresh requests with the same token at exactly the same moment could both
  succeed; closing that needs a database transaction or concurrency token.
- Expired refresh-token rows are not cleaned up.
- Collections have no ownership check.
- Published outbox rows and processed-message records are never cleaned up.
