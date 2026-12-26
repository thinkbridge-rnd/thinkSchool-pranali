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

    // A correctly signed internal token that expired five minutes ago (real time, which the JWT handler uses).
    public static string CreateExpired(string userId, params string[] scopes)
    {
        var claims = new List<Claim> { new("sub", userId) };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        return Build(claims, DateTime.UtcNow.AddMinutes(-5));
    }

    // Same shape as a Microsoft Entra token: Entra issuer and audience, permission in "scp".
    // The issuer routes it to the Entra scheme. It is signed with the test key, not by Microsoft.
    public static string CreateEntra(string userId, string scp)
    {
        var claims = new List<Claim>
        {
            new("sub", userId),
            new("scp", scp)
        };

        return Build(
            claims, DateTime.UtcNow.AddMinutes(5),
            QuotesApiFactory.EntraIssuer, QuotesApiFactory.EntraAudience);
    }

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

    // Issuer and audience default to the internal ones.
    private static string Build(
        List<Claim> claims, DateTime expires,
        string issuer = QuotesApiFactory.Issuer, string audience = QuotesApiFactory.Audience)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = issuer,
            Audience = audience,
            // An expired token also needs a NotBefore in the past, or creating it fails.
            NotBefore = expires.AddMinutes(-10),
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
