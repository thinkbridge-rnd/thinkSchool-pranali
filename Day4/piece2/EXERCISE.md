# Day 4 – Piece 2: Raising authentication coverage

## Objective

Bring line coverage of the authentication code to at least 80%. Then look at every
uncovered branch and either cover it with a meaningful regression test or remove it
if it is truly dead code. No tests written only to raise the number.

This piece is a copy of `Day4/piece1` (the API and the SQL Server integration tests),
so Piece 1 and its pull request stay exactly as submitted. Only test code changed:
the application code in `Day4/piece2/QuotesApi` is identical to `Day4/piece1/QuotesApi`.

## How coverage was measured

From the repository root, with Docker running (the tests start SQL Server with
Testcontainers):

```powershell
dotnet test Day4/piece2/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj `
  --settings Day4/piece2/coverlet.runsettings `
  --collect:"XPlat Code Coverage" `
  --results-directory C:\temp\day4-piece2-baseline
```

- `--collect:"XPlat Code Coverage"` runs coverlet and writes `coverage.cobertura.xml`
  into a new GUID folder under the results directory.
- `--settings` applies `coverlet.runsettings`, which excludes the generated EF Core
  migrations. Every measurement below used the same settings, so the numbers compare.
- In the report, `<line hits="0">` is a line that never ran, and
  `condition-coverage="50% (1/2)"` is a condition where only one side was tested.

"Authentication" here means these files: `AuthEndpointExtensions`, `AuthSchemes`,
`AuthService`, `TokenService`, `TokenHasher`, `UserRepository`,
`RefreshTokenRepository`, `QuoteOwnerHandler`, and the auth models, settings and DTOs.
`InfrastructureExtensions` mixes database, auth and seeding setup, so it is counted
only in the overall number.

## Results

| | Baseline | Final |
|---|---|---|
| Tests | 18 / 18 passing | **40 / 40 passing** |
| Overall line coverage | 81.76% (771 / 943) | **85.37%** (805 / 943) |
| Overall branch coverage | 60.13% (95 / 158) | **71.52%** (113 / 158) |
| Auth line coverage | 92.47% (270 / 292) | **98.97%** (289 / 292) |
| Auth branch coverage | 70.59% (24 / 34) | **97.06%** (33 / 34) |
| Migration classes in the report | 0 | 0 |

The 80% line target was already met at the start, because Piece 1 had added auth
tests. So the real work in this piece was the uncovered **branches**: branch coverage
on the auth code went from 70.59% to 97.06%.

## Regression tests added (22 test cases)

**`AuthEndpointTests.cs`**

| Test | What it protects |
|---|---|
| `Login_InvalidInput_Returns400ValidationProblem` (5 cases) | Empty, blank or 255-character email, and empty or 129-character password, each give 400 with the right field in `errors`. |
| `Login_UnknownEmail_Returns401SameAsWrongPassword` | An unknown email and a wrong password give the same status and title, so nobody can find out which emails have accounts. |
| `RefreshOrLogout_EmptyToken_Returns400ValidationProblem` (2 cases) | Refresh and logout reject an empty token with a `refresh_token` error. |
| `Refresh_UnknownToken_Returns401` | A token the server never issued is rejected. |
| `Logout_UnknownToken_Returns204` | Logout does not reveal whether a token exists. |
| `Logout_SameTokenTwice_Returns204BothTimes` | Retrying logout (for example after a network error) still succeeds. |

**`BearerTokenTests.cs`**

| Test | What it protects |
|---|---|
| `PostQuote_MalformedBearerToken_Returns401` (`abc`, `a.b.c`) | Broken tokens give 401, not a server error. |
| `PostQuote_TokenWithoutUserId_Returns401` | A signed token with no user id cannot create a quote, because the owner comes from the token. |
| `DeleteQuote_TokenWithoutUserId_Returns403AndKeepsQuote` | Without a user id nobody can prove ownership, so the delete is refused and the quote stays. |

**`EntraTokenTests.cs`** (offline, see below)

| Test | What it protects |
|---|---|
| `PostQuote_ValidEntraToken_IsReadOnly_Returns403` (2 cases: client-id audience and `api://` audience) | A valid Entra token is routed to the Entra scheme and accepted (403, not 401), and Entra users stay read-only. |
| `PostQuote_InvalidEntraToken_Returns401` (5 cases) | Rejected: signed with another key, wrong audience, expired, issuer of another tenant, and signed with the internal HS256 key. |

Each invalid Entra token differs from the valid one in exactly one property, so each
401 has a single cause.

### Testing Entra without Microsoft

The Entra scheme normally downloads Microsoft's signing keys from
`login.microsoftonline.com`, which is why that path had no tests. The test project now:

- signs Entra-style v2 tokens with a local RSA key (`Support/TestEntraTokens.cs`);
- gives the Entra scheme that key and issuer directly in `QuotesApiFactory`, so it has
  nothing to download, while the app's own Entra rules (audiences, RS256 only, lifetime)
  still apply;
- uses test tenant and client ids instead of the real ones in `appsettings.json`;
- sets `NoNetworkHandler` as the Entra scheme's HTTP handler, so any attempt to reach
  the network fails the test.

No application code was changed for this.

## Entra users are read-only by design

The write policy (`can-edit-quotes`) requires a claim named `scope` with the value
`quotes.write`. Our own tokens get one `scope` claim per word in the user's
`Users.Scopes` column, which an admin controls.

Entra tokens carry their scopes in `scp` instead: one space-separated string that
describes what the client app may do, not what this user may do. Entra users also have
no row in `Users`. Day 3 Piece 2 therefore made them read-only on purpose.

The test token deliberately claims `scp: quotes.write` and still gets 403. That proves
an Entra token cannot reach write access by claiming the scope.

If Entra users ever need to write, simply accepting `scp` would be unsafe: every user
who can sign in to the SPA would get write access. The safe design would be:

- an app role (for example `Quotes.Writer`) assigned only to chosen users;
- a handler that, for Entra tokens, requires both the `quotes.write` scope and that role;
- the Entra `oid` as the owner id, with a prefix.

## Remaining uncovered code, kept on purpose

| Code | Why it stays uncovered |
|---|---|
| `AuthService.cs` lines 86–87 (`if (user is null) return null;` during refresh) | Refresh tokens are cascade-deleted with their user, and no endpoint deletes users, so this only happens if a user is deleted between two database reads. Without the check, `CreateTokens(null)` would crash with a 500. It is kept as a safety net. A test would need an unreliable race. |
| `SystemClock.cs` line 5 | Tests replace the real clock with `FakeClock` on purpose, so time can be controlled. |
| `RefreshToken.cs` line 5 (`Id` getter) | Only EF Core reads it. A test for it would be artificial. |
| `InfrastructureExtensions.cs` lines 31–39 | The SQLite branch and the unknown-provider error. The tests always use SQL Server. |

No code was removed. The two candidates investigated turned out to be needed (see the
reflection below).

Outside authentication, the largest gaps are the collection not-found and wrong-owner
paths in `CollectionService` and `CollectionRepository`, and the 500 response in
`ExceptionMiddleware`. They are not part of this piece.

## CI

On this branch, `.github/workflows/ci.yml` now points `TEST_PROJECT` and
`COVERAGE_SETTINGS` at `Day4/piece2`. Everything else is unchanged:

- triggers: push to any branch, and pull requests to `main`;
- .NET 10, then restore, build and test;
- TRX and Cobertura artifact uploads;
- the 70% line-coverage gate;
- the job name `Build and test`, which branch protection on `main` requires.

## Reflection

**Which uncovered branch surprised you most, and what did you learn from covering it?**

The `catch (ArgumentException)` in `AuthSchemes.SelectScheme` (lines 47–50). I expected
it to be dead code, because the method already calls `CanReadToken` first, and I was
ready to suggest removing it. The `abc` test only reached the earlier
`CanReadToken == false` branch. But `a.b.c` has three dot-separated parts, so it
passes `CanReadToken`, and then reading its contents throws. The coverage report showed
exactly those lines turning green.

That `catch` is what turns a malformed token into a normal 401. Without it, the
exception would happen while ASP.NET is choosing the authentication scheme, and the
client would get a 500. I learned that an uncovered branch is a question to
investigate, not proof of dead code. A quick check that the input is readable does not
guarantee that reading it will succeed. Writing the test that reaches the line is the
honest way to decide whether to keep it, and the test now protects it from being
removed later.
