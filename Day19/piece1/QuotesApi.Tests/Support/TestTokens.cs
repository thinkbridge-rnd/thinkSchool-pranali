using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi.Tests.Support;

// Makes signed tokens with the claims a test needs, without going through login.
internal static class TestTokens
{
    public static AuthenticationHeaderValue Bearer(string userId, params string[] scopes) =>
        new("Bearer", Build([new Claim("sub", userId)], scopes));

    // A correctly signed token that says nothing about who the user is (no "sub" claim).
    public static AuthenticationHeaderValue BearerWithoutUserId(params string[] scopes) =>
        new("Bearer", Build([], scopes));

    private static string Build(List<Claim> claims, string[] scopes)
    {
        claims.AddRange(scopes.Select(scope => new Claim("scope", scope)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = QuotesApiFactory.Issuer,
            Audience = QuotesApiFactory.Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(QuotesApiFactory.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
