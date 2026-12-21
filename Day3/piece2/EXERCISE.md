# Day 3 piece 2: authorization with policies

Authentication answers "who are you" (a bad or missing token gives **401**). Authorization answers "may you do this" (a valid token that is not allowed gives **403**). This piece adds two policies and tests that show the 403.

Policies hold the rules in one place. An endpoint only names the policy it needs, so a change such as "editors may also write quotes" means editing one policy and no endpoints. `RequireRole("admin")` would repeat a role string on every endpoint.

## The two policies

Both are defined in `Program.cs`, and the names live in `Extensions/Policies.cs`.

```csharp
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.CanEditQuotes, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(TokenService.ScopeClaimType, Policies.QuotesWriteScope));

    options.AddPolicy(Policies.CanDeleteOwnQuote, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new QuoteOwnerRequirement()));
});
builder.Services.AddScoped<IAuthorizationHandler, QuoteOwnerHandler>();
```

`Policies.CanEditQuotes` is `"can-edit-quotes"`, `Policies.QuotesWriteScope` is `"quotes.write"`, and `Policies.CanDeleteOwnQuote` is `"can-delete-own-quote"`.

### Policy 1, claim-based: `can-edit-quotes`

The token must carry a `scope` claim with the value `quotes.write`. It is applied with `.RequireAuthorization("can-edit-quotes")` on quote `POST` and `DELETE`.

The token service puts one `scope` claim in the token for each word in the user's `Scopes` column. One claim per scope matters: `RequireClaim` matches an exact value, so a single claim holding `quotes.read quotes.write` would not match.

```csharp
foreach (var scope in user.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
{
    claims.Add(new Claim(ScopeClaimType, scope));
}
```

### Policy 2, custom requirement: `can-delete-own-quote`

A claim cannot say whether *this* quote is yours, because that depends on the quote being deleted. So there is a requirement and a handler.

```csharp
public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;

public sealed class QuoteOwnerHandler(ILogger<QuoteOwnerHandler> logger)
    : AuthorizationHandler<QuoteOwnerRequirement, Quote>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        QuoteOwnerRequirement requirement,
        Quote quote)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

        // A quote with no owner (created before ownership was tracked) is never deletable here.
        if (!string.IsNullOrEmpty(userId) &&
            string.Equals(userId, quote.CreatedByUserId, StringComparison.Ordinal))
        {
            context.Succeed(requirement);
        }
        else
        {
            logger.LogWarning(
                "User {UserId} was denied access to quote {QuoteId}: not the owner",
                userId, quote.Id);
        }

        return Task.CompletedTask;
    }
}
```

The handler only calls `Succeed`. A requirement that is not satisfied fails by default; `Fail()` would be a hard veto over every other handler, which is not needed here. It is registered with `AddScoped`. It only needs a logger today, so a singleton would also work, but scoped is the safe choice if a repository is injected later.

`Quote.CreatedByUserId` is saved from the verified token when a quote is created, through `Quote.Create`. It is never read from the request body.

### How policy 2 is applied (a deviation to note)

Policy 1 is applied with `.RequireAuthorization("can-edit-quotes")`. Policy 2 is applied inside the endpoint by name, through `IAuthorizationService`:

```csharp
group.MapDelete("/{id:int}", async (
    int id,
    ClaimsPrincipal user,
    IQuoteRepository repository,
    IAuthorizationService authorization,
    CancellationToken cancellationToken) =>
{
    var quote = await repository.GetByIdAsync(id, cancellationToken);

    if (quote is null)
        return Results.NotFound();

    // Needs the quote itself, so it is checked here and not on the endpoint.
    var ownership = await authorization.AuthorizeAsync(
        user, quote, Policies.CanDeleteOwnQuote);

    if (!ownership.Succeeded)
        return Results.Forbid();

    var deleted = await repository.DeleteAsync(id, cancellationToken);

    return deleted ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization(Policies.CanEditQuotes);
```

`.RequireAuthorization("can-delete-own-quote")` on the endpoint would run before the quote is loaded, so the handler would have no quote to compare. This is resource-based authorization: the endpoint loads the resource and hands it to the policy.

The order of answers on `DELETE` is: no token `401`, no `quotes.write` scope `403`, quote not found `404`, not the owner `403`, otherwise `204`.

## Tests showing 403

The tests are in `QuotesApi.Tests`. `QuotesApiFactory` starts the real API in memory with its own signing key and a temporary SQLite file, and `TestTokens` makes tokens with the claims a test needs. They need no user-secrets.

```powershell
cd QuotesApi.Tests
dotnet test
```

Result on 2026-12-09 (before the Day 2 suites were restored into this piece):

```
Passed Post_without_a_token_returns_401
Passed Post_without_the_write_scope_returns_403
Passed Delete_without_the_write_scope_returns_403_even_for_the_owner
Passed Delete_someone_elses_quote_returns_403
Passed Delete_a_quote_with_no_owner_returns_403
Passed Delete_own_quote_returns_204
Passed Delete_a_missing_quote_returns_404
Passed Post_saves_the_owner_from_the_token_and_ignores_the_request_body
Passed!  - Failed: 0, Passed: 8, Skipped: 0, Total: 8
```

Re-run on 2026-12-21, after the Entra scope mapping change (Option A): `QuotesApi.Tests` passed 52 of 52 (27 Day 2 tests, 12 internal authentication and authorization tests, 13 Entra tests and mapping unit tests), `Tests.Domain` passed 36 of 36, with 0 failed and 0 skipped.

| Test | Status | Policy |
| --- | --- | --- |
| `POST` with no token | 401 | authentication |
| `POST` without `quotes.write` | **403** | policy 1 (claim) |
| `DELETE` without `quotes.write`, even as owner | **403** | policy 1 (claim) |
| `DELETE` someone else's quote | **403** | policy 2 (custom) |
| `DELETE` a quote with no owner | **403** | policy 2 (custom) |
| `DELETE` own quote | 204 | success |
| `DELETE` a missing quote | 404 | |
| `POST` saves the owner from the token, not the body | 201 | |
| Entra `access_as_user`: `POST` and `DELETE` of its own quote | 403 | policy 1 (claim), read-only Entra |
| Entra `quotes.read quotes.write` in `scp`: `POST` | 201 | policy 1 (claim), after mapping |
| internal-signed token with `scp: access_as_user` | 403 | not translated (internal scheme) |

The 403 tests also check that the quote still exists afterwards, so a 403 that deleted the quote anyway would fail.

### The tests can fail

I broke each rule in throwaway copies and ran the suite:

| What I broke | Tests that failed |
| --- | --- |
| Removed the scope check from policy 1, and saved owner `"0"` on `POST` | the two policy 1 403 tests and the owner test |
| The handler lets a quote with no owner through | `Delete_a_quote_with_no_owner_returns_403` only |
| The handler lets any logged-in user delete | someone else's quote and no-owner quote 403 tests |
| Removed the `scp` to `scope` mapping (checked in a scratch copy) | `Entra_token_with_quotes_write_in_scp_can_create_a_quote` only: expected 201, got 403 |

## Manual curl results (historical, not re-run)

Recorded before the tests existed and before the Option A change. Not re-run. The Entra row is superseded by the live check in the Entra section below. The user had the scopes shown.

| Caller | `POST` | `DELETE` | `GET` |
| --- | --- | --- | --- |
| `quotes.write` | 201 | 204 | 200 |
| no scopes | 403 | 403 | 200 |
| `quotes.read` only | 403 | 403 | 200 |
| `quotes.read quotes.write` | 201 | 204 | 200 |
| no token | 401 | | |
| a real Microsoft Entra token | 403 | | 200 |

For `DELETE` as user 1 with `quotes.write`: my own quote gave `204`, someone else's gave `403`, a quote with no owner gave `403`, and a missing quote gave `404`. Correction: only the ownership denial writes a log line, with the user and quote IDs and no token. A refused scope check writes none, so the earlier wording about one line per refused delete was wrong.

## Entra tokens: read-only (Option A)

Microsoft Entra users can sign in to this API, and they are read-only. An Entra
token passes validation and gets `403` on `POST` and `DELETE`.

Two different values:

- `access_as_user` is the Entra permission for the client app to act for the
  signed-in user. It does not mean the API allows writes.
- `quotes.write` is this API's own write permission. The `can-edit-quotes` policy
  checks for it.

The policy is `RequireClaim("scope", "quotes.write")` in `Program.cs`. After an Entra
token is validated, `Authorization/EntraClaimMapping.cs` copies each value in `scp`
into a `scope` claim, unchanged. So `scp: access_as_user` becomes
`scope: access_as_user`, and the policy fails. An Entra token gets write access only
if its `scp` contains `quotes.write`, which requires that permission to exist in the
Azure app registration. This piece does not create it.

How each test type is labelled:

- `EntraClaimMappingTests` tests the translation on its own, with no HTTP.
- `EntraAuthorizationTests` sends requests through the real `EntraJwt` scheme and the
  real policies. The tokens are Entra-shaped (Entra issuer, Entra audience, `scp`
  claim) but are signed with a test key. `QuotesApiFactory` replaces only the
  signature check, because a test cannot download Microsoft's keys offline. These
  tests do not prove that a real Microsoft token is accepted.
- `AuthenticationTests.Internal_signed_token_with_scp_access_as_user_is_not_translated_and_gets_403`
  shows that an internal-signed token with `scp` is not translated. It is not an
  Entra test.

Live check, 2026-12-21: a real token from the Azure CLI
(`az account get-access-token --scope api://<client id>/.default`) was sent to a
scratch copy of the API. That copy used the real Entra scheme, with no test stand-in.
The token's issuer was on `login.microsoftonline.com`, its audience was the client
ID, its `ver` was `2.0`, and its `scp` was `access_as_user`. The token itself is not
recorded here.

| Request | Result |
| --- | --- |
| `POST` with no token | 401 |
| `POST` with the Entra token | 403 |
| `GET /api/quotes` (public) | 200 |
| `POST` with an internal token (seed user with `quotes.write`) | 201 |

Not covered by a live check: an Entra token that carries `quotes.write` (that would
need the Azure change above), and `DELETE` with a real Entra token. Entra `roles`
claims are not read.

## Things to know

- **Microsoft users are read-only in this piece (Option A).** An Entra token carries `scp` (a single space-separated string such as `access_as_user`), not a `scope` claim, and its users have no row in `Users`, so they get 403 on `POST` and `DELETE`. The API now copies `scp` into separate `scope` claims, so writing for them would need `quotes.write` added as a permission in Azure. App roles could later control which users may write, since a scope only describes what the client app may do; this API does not read app roles yet.
- **The `Users.Scopes` column** (a space-separated list, with a migration) decides which users get `quotes.write`. Without it every user would have the claim and policy 1 could never fail for a real user. The seed user gets `quotes.write` by default. `--Seed:Scopes=` on the command line (or a single space in the environment variable) creates a user with no permissions, because PowerShell deletes an environment variable set to an empty string.
- **The seed default grants write access**, so a missing `Seed:Scopes` setting means more access, not less. That is acceptable for a demo seed, not for production.
- **Scopes are copied into the token at login.** Removing a user's scope does not affect tokens already issued until they expire (15 minutes). Refresh reloads the user, so new tokens carry the change.
- **The incoming `sub` claim is exposed as `ClaimTypes.NameIdentifier`.** ASP.NET Core renames it by default. I checked this on a real token before using it, because looking for `"sub"` would have left every owner empty.
- **A quote is read twice on delete** (once to authorize, once inside `DeleteAsync`). The owner never changes, so there is no security gap, but it is one extra query.
- **A 403 on someone else's quote shows that the quote exists.** Some APIs return 404 to hide that; the exercise asks for 403.
- **Quotes created before this change have no owner** and are refused by policy 2.
- **The tests make their own tokens**, so they do not cover the login endpoint. They ran locally on a temporary database, not on a deployed API.
