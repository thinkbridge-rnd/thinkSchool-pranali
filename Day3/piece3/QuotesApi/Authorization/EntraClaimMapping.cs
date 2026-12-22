using System.Security.Claims;
using QuotesApi.Services;

namespace QuotesApi.Authorization;

// Turns the permissions in a validated Microsoft Entra token into standard "scope" claims,
// so the same policy can read Entra and internal tokens.
public static class EntraClaimMapping
{
    // Entra puts granted permissions in "scp", a single space-separated string such as "access_as_user".
    public const string ScpClaimType = "scp";

    // The long claim-type name that JwtBearer uses for "scp" when MapInboundClaims is on.
    public const string MicrosoftScopeClaimType =
        "http://schemas.microsoft.com/identity/claims/scope";

    // Adds one "scope" claim per value found in "scp". The value is copied as it is:
    // "access_as_user" stays "access_as_user" and never becomes "quotes.write".
    public static void AddStandardScopeClaims(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity identity)
            return;

        var scopes = new HashSet<string>(
            identity.FindAll(TokenService.ScopeClaimType).Select(c => c.Value),
            StringComparer.Ordinal);

        // Materialised first, so the identity is not changed while it is being read.
        var entraScopes = identity.FindAll(c =>
                c.Type == ScpClaimType || c.Type == MicrosoftScopeClaimType)
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();

        foreach (var scope in entraScopes)
        {
            // A value already present as a "scope" claim is not added twice.
            if (scopes.Add(scope))
                identity.AddClaim(new Claim(TokenService.ScopeClaimType, scope));
        }
    }
}
