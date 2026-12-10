using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Quotes.Tests.Integration.Support;

// Makes tokens shaped like Microsoft Entra ID v2 access tokens, signed with a local RSA key.
// QuotesApiFactory tells the Entra scheme to trust this key, so no request goes to Microsoft.
public static class TestEntraTokens
{
    public const string TenantId = "11111111-2222-3333-4444-555555555555";
    public const string ClientId = "66666666-7777-8888-9999-000000000000";
    public const string Audience = "api://66666666-7777-8888-9999-000000000000";

    // Same format as a real v2 issuer; AuthSchemes routes it to the Entra scheme by its prefix.
    public static readonly string Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    // The key our fake "Entra" signs with. A second key stands in for an attacker's key.
    public static readonly RsaSecurityKey SigningKey = NewRsaKey("test-entra-key");
    public static readonly RsaSecurityKey OtherKey = NewRsaKey("attacker-key");

    // What the Entra scheme would normally download from login.microsoftonline.com.
    public static OpenIdConnectConfiguration OpenIdConfiguration
    {
        get
        {
            var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            configuration.SigningKeys.Add(SigningKey);
            return configuration;
        }
    }

    public static string Create(
        string? audience = null,
        string? issuer = null,
        DateTime? expires = null,
        SigningCredentials? signingCredentials = null)
    {
        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(30);

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "entra-user-subject"),
                new Claim("oid", "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
                new Claim("tid", TenantId),
                new Claim("ver", "2.0"),
                // Entra puts delegated scopes in "scp", space-separated.
                new Claim("scp", "quotes.write")
            ]),
            Issuer = issuer ?? Issuer,
            Audience = audience ?? ClientId,
            IssuedAt = expiresAt.AddMinutes(-60),
            NotBefore = expiresAt.AddMinutes(-60),
            Expires = expiresAt,
            SigningCredentials = signingCredentials
                ?? new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static RsaSecurityKey NewRsaKey(string keyId) =>
        new(RSA.Create(2048)) { KeyId = keyId };
}
