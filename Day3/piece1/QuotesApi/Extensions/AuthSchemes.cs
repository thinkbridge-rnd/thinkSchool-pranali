namespace QuotesApi.Extensions;

public static class AuthSchemes
{
    // Our own HS256 tokens, for internal callers.
    public const string Internal = "InternalJwt";

    // Microsoft Entra ID tokens, for SPA users.
    public const string Entra = "EntraJwt";
}
