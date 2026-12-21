namespace QuotesApi.Extensions;

using Microsoft.IdentityModel.JsonWebTokens;

public static class AuthSchemes
{
    // Our own HS256 tokens, for internal callers.
    public const string Internal = "InternalJwt";

    // Microsoft Entra ID tokens, for SPA users.
    public const string Entra = "EntraJwt";

    // Router: picks Internal or Entra for each request. It does not validate anything itself.
    public const string Dynamic = "DynamicAuth";

    private static readonly string[] EntraIssuerPrefixes =
    [
        "https://login.microsoftonline.com/",
        "https://sts.windows.net/"
    ];

    private static readonly JsonWebTokenHandler TokenReader = new();

    // Reads the token WITHOUT validating it and looks at the issuer only.
    // The chosen scheme still does the real signature, audience and expiry checks.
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
}
