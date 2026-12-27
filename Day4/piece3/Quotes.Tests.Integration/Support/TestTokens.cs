using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Quotes.Tests.Integration.Support;

// Makes signed tokens with the claims a test needs, without going through login.
public static class TestTokens
{
    // A valid internal token with the given scopes.
    public static string Create(string userId, params string[] scopes)
    {
        var claims = new List<Claim> { new("sub", userId) };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        return Build(claims, DateTime.UtcNow.AddMinutes(5));
    }

    // A correctly signed token that says nothing about who the user is (no "sub" claim).
    public static string CreateWithoutUserId(params string[] scopes) =>
        Build(scopes.Select(scope => new Claim("scope", scope)).ToList(), DateTime.UtcNow.AddMinutes(5));

    // A correctly signed internal token that expired five minutes ago (real time, which the JWT handler uses).
    public static string CreateExpired(string userId, params string[] scopes)
    {
        var claims = new List<Claim> { new("sub", userId) };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        return Build(claims, DateTime.UtcNow.AddMinutes(-5));
    }

    // The same fake tenant key that TestEntraTokens signs with and the factory trusts.
    private static readonly RsaSecurityKey EntraKey = TestEntraTokens.SigningKey;

    // A token shaped like a Microsoft Entra v2 access token: Entra issuer, RS256 signature,
    // and the permission in "scp", not "scope". The optional values let a test break one thing.
    public static string CreateEntra(
        string userId,
        string scp,
        string issuer = QuotesApiFactory.EntraIssuer,
        string audience = QuotesApiFactory.EntraClientId,
        int expiresInMinutes = 5,
        SigningCredentials? signedWith = null)
    {
        var claims = new List<Claim>
        {
            new("sub", userId),
            new("scp", scp)
        };

        return Build(claims, DateTime.UtcNow.AddMinutes(expiresInMinutes), issuer, audience,
            signedWith ?? new SigningCredentials(EntraKey, SecurityAlgorithms.RsaSha256));
    }

    // Signs like Entra, with the same key ID, but with a key the tenant never published.
    public static SigningCredentials UntrustedEntraSigning() =>
        new(NewRsaKey(), SecurityAlgorithms.RsaSha256);

    // How the API signs its own internal tokens.
    public static SigningCredentials InternalSigning() =>
        new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
            SecurityAlgorithms.HmacSha256);

    private static RsaSecurityKey NewRsaKey() =>
        new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    // A correctly signed internal token whose only fault is its issuer.
    // issuerJson is the raw JSON value of "iss" (null or "" in quotes); pass C# null to leave the claim out.
    // Built by hand because the token handler cannot write "iss": null.
    public static string CreateWithIssuerJson(string? issuerJson)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        var issuerClaim = issuerJson is null ? "" : $",\"iss\":{issuerJson}";
        var payload =
            $$"""{"sub":"1","scope":"quotes.write","aud":"{{QuotesApiFactory.Audience}}","exp":{{expires}}{{issuerClaim}}}""";

        var header = Base64UrlEncoder.Encode("""{"alg":"HS256","typ":"JWT"}""");
        var signingInput = $"{header}.{Base64UrlEncoder.Encode(payload)}";
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(QuotesApiFactory.Key),
            Encoding.ASCII.GetBytes(signingInput));

        return $"{signingInput}.{Base64UrlEncoder.Encode(signature)}";
    }

    private static string Build(List<Claim> claims, DateTime expires) =>
        Build(claims, expires, QuotesApiFactory.Issuer, QuotesApiFactory.Audience, InternalSigning());

    private static string Build(
        List<Claim> claims, DateTime expires,
        string issuer, string audience, SigningCredentials signingCredentials)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = issuer,
            Audience = audience,
            // An expired token also needs a NotBefore in the past, or creating it fails.
            NotBefore = expires.AddMinutes(-10),
            Expires = expires,
            SigningCredentials = signingCredentials
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
