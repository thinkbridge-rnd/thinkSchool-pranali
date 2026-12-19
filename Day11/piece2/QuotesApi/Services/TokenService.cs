using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;

namespace QuotesApi.Services;

public class TokenService(
    IOptions<JwtOptions> options,
    IClock clock) : ITokenService
{
    public const string ScopeClaimType = "scope";

    private readonly JwtOptions _settings = options.Value;

    public TokenResult CreateTokens(User user)
    {
        var now = clock.UtcNow.UtcDateTime;
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.SigningKey));

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        // One claim per scope, so RequireClaim("scope", "quotes.write") matches an exact value.
        foreach (var scope in user.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            claims.Add(new Claim(ScopeClaimType, scope));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(_settings.AccessTokenLifetime),
            SigningCredentials = new SigningCredentials(
                signingKey, SecurityAlgorithms.HmacSha256)
        };

        var accessToken = new JsonWebTokenHandler().CreateToken(descriptor);
        var refreshToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(64));

        return new TokenResult(
            accessToken, refreshToken, (int)_settings.AccessTokenLifetime.TotalSeconds);
    }
}
