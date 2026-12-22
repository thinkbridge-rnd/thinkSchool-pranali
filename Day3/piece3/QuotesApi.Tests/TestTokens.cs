using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi.Tests;

// Makes signed tokens with exactly the claims a test needs, without going through login.
public static class TestTokens
{
    // A valid internal token with the given scopes.
    public static string Create(string userId, params string[] scopes)
    {
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, userId) };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        return Build(claims, DateTime.UtcNow.AddMinutes(5));
    }

    // A correctly signed internal token that expired five minutes ago.
    public static string CreateExpired(string userId, params string[] scopes)
    {
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, userId) };
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        return Build(claims, DateTime.UtcNow.AddMinutes(-5));
    }

    // Same shape as a Microsoft token: the permission is in "scp", not "scope".
    public static string CreateEntra(string userId, string scp)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId),
            new("scp", scp)
        };

        return Build(claims, DateTime.UtcNow.AddMinutes(5));
    }

    // Entra-shaped: the issuer and audience are the configured Entra values, and the permission is in "scp".
    // It is signed with the TEST key, so it is not a Microsoft-issued token. It only passes the test stand-in
    // described in QuotesApiFactory.
    public static string CreateEntraShaped(string userId, string scp, string issuer, string audience)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId),
            new("scp", scp)
        };

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static string Build(List<Claim> claims, DateTime expires)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = QuotesApiFactory.Issuer,
            Audience = QuotesApiFactory.Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
