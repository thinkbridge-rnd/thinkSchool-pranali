# Day 3 exercise: Entra ID tokens next to my own JWT

This API accepts two kinds of bearer token:

- **Internal JWT** (`InternalJwt`): signed by this API with HS256, for internal callers.
- **Entra JWT** (`EntraJwt`): issued by Microsoft Entra ID, for SPA users.

A policy scheme, `DynamicAuth`, is the default scheme. It looks at the token's `iss` claim and forwards the request to one of the two. It does not validate anything itself.

## Azure setup (done in the Azure portal)

| Item | Value |
| --- | --- |
| App registration | `QuotesApi`, single tenant |
| Tenant ID | `2d0a4faa-ad8c-4c99-b1ec-b7604d914ea0` |
| Client ID | `d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2` |
| Application ID URI (audience) | `api://d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2` |
| Scope | `access_as_user` |
| Access token version | `requestedAccessTokenVersion: 2` |
| Authorized client | Azure CLI (`04b07795-8ddb-461a-bbee-02f9e1bf7b46`), so `az` can request a token for this API |

These are identifiers, not secrets. The app registration has no client secret.

## Auth setup in code

`Program.cs` turns authentication and authorization on:

```csharp
app.UseAuthentication();
app.UseAuthorization();
```

The schemes are registered in `Extensions/InfrastructureExtensions.cs`:

```csharp
services.AddAuthentication(AuthSchemes.Dynamic)
    .AddPolicyScheme(AuthSchemes.Dynamic, AuthSchemes.Dynamic, options =>
        options.ForwardDefaultSelector = AuthSchemes.SelectScheme)
    .AddJwtBearer(AuthSchemes.Internal, _ => { })
    .AddJwtBearer(AuthSchemes.Entra, _ => { });

services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
    .Configure<IOptions<EntraIdSettings>>((bearer, entra) =>
    {
        var settings = entra.Value;

        bearer.Authority = settings.Authority; // https://login.microsoftonline.com/{tenant}/v2.0
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            // v2 tokens carry the client ID as the audience; v1 tokens carry the api:// URI.
            ValidAudiences = [settings.Audience, settings.ClientId],
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateLifetime = true
        };
    });
```

The router is `Extensions/AuthSchemes.cs`:

```csharp
public static string SelectScheme(HttpContext context)
{
    var header = context.Request.Headers.Authorization.ToString();

    if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        return Internal;

    var token = header["Bearer ".Length..].Trim();

    try
    {
        if (!TokenReader.CanReadToken(token))
            return Internal;

        var issuer = TokenReader.ReadJsonWebToken(token).Issuer;

        // A token with "iss": null has no issuer to match; InternalJwt rejects it with a 401.
        if (string.IsNullOrEmpty(issuer))
            return Internal;

        return EntraIssuerPrefixes.Any(prefix =>
            issuer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ? Entra
            : Internal;
    }
    catch (ArgumentException)
    {
        // Malformed token: let InternalJwt reject it with a normal 401.
        return Internal;
    }
}
```

`EntraIssuerPrefixes` holds `https://login.microsoftonline.com/` and `https://sts.windows.net/`. The selector only reads the token; the scheme it picks still checks the signature, audience and expiry. A token with no `iss` claim, or with `"iss": null`, goes to `InternalJwt`, which rejects it with a 401.

## curl with an Entra-issued token

Run on 2026-12-09 on my machine, against a temporary SQLite database. The token came from my own app registration. This run was not repeated on 2026-12-21: it needs a fresh token from `az`, and the Entra branch of `SelectScheme` is unchanged. The result below is from 2026-12-09, before the Day 2 baseline was restored.

```powershell
$az = "C:\Program Files\Microsoft SDKs\Azure\CLI2\wbin\az.cmd"
$TOKEN = (& $az account get-access-token --scope api://d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2/.default --query accessToken -o tsv).Trim()

'{"author":"Bob","text":"Hello from Entra"}' | curl.exe -i -X POST "http://localhost:5183/api/quotes" `
  -H "Content-Type: application/json" `
  -H "Authorization: Bearer <ENTRA_ACCESS_TOKEN>" --data-binary '@-'
```

(`<ENTRA_ACCESS_TOKEN>` stands for `$TOKEN`. The real token is not saved here because it works like a password until it expires.)

Response:

```
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Wed, 09 Dec 2026 06:06:13 GMT
Server: Kestrel
Location: /api/quotes/1
Transfer-Encoding: chunked

{"id":1,"author":"Bob","text":"Hello from Entra"}
```

The claims in that token (decoded, not secret):

| Claim | Value |
| --- | --- |
| `iss` | `https://login.microsoftonline.com/2d0a4faa-ad8c-4c99-b1ec-b7604d914ea0/v2.0` |
| `aud` | `d7eee0b4-7d0e-4dea-8b76-6b314b5a52a2` |
| `ver` | `2.0` |
| `scp` | `access_as_user` |

The `aud` claim is the bare client ID, not the `api://` form. My first attempt used only the `api://` value as the valid audience, and the API returned `401 The audience '(null)' is invalid`. The fix was to accept both forms of my own app's audience.

## Checks that should fail

| Request | Result |
| --- | --- |
| No token | `401 Unauthorized`, `WWW-Authenticate: Bearer` |
| Garbage token `abc.def` | `401 Unauthorized`, `WWW-Authenticate: Bearer error="invalid_token"` (no crash) |
| Real Entra token with a tampered signature | `401`, `The signature is invalid` |
| Token for another app (Microsoft Graph) | `401` |
| My own internal JWT | `201 Created` (still works) |

### Re-check on 2026-12-21 (restored Day 2 baseline and null-`iss` fix)

Run against a fresh scratch SQLite database on port 5190, with a throwaway signing key and a placeholder seed user. Only status codes were recorded. The "Before the fix" column is the same request against the copy from before this change.

| Request | Result now | Before the fix |
| --- | --- | --- |
| No token | `401` | `401` |
| Garbage token `abc.def` | `401` | `401` |
| Unsigned token (`alg: none`), no `iss` | `401` | `401` |
| HS256 token, no `iss`, bad signature | `401` | `401` |
| RS256 token, no `iss`, bad signature | `401` | `401` |
| HS256 token, `"iss": null`, bad signature | `401` | **`500`** |
| HS256 token, `"iss"` is a number, bad signature | `401` | `401` |
| HS256 token, `"iss"` is an array, bad signature | `401` | `401` |
| RS256 token, Entra issuer, bad signature | `401` | not tested |
| Internal JWT from `/api/auth/login` | `201` | `201` |

The `500` came from a `NullReferenceException` in `SelectScheme`, which the exception middleware reported as unexpected. The Entra-issuer row returns `401`, but the server log has no JWT-handler messages, so this check does not show which handler rejected the token. Microsoft's OpenID metadata URL returned `200` from the same machine during this check.

Not re-run on 2026-12-21: the tampered real Entra token and the Microsoft Graph token. Their results above are from 2026-12-09.

## What is not proven

- The Graph token was rejected with `The signature is invalid`, not with an audience error, so that run does not isolate the audience check by itself. The earlier `The audience ... is invalid` response is the evidence that the audience check runs.
- Everything ran locally. Nothing is deployed, and no SPA obtained a token through a browser login.
- The 2026-12-21 re-check does not show that a real Entra token still works. That needs a fresh token from `az`, which was not generated in this phase.
