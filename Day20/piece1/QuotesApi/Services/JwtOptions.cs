namespace QuotesApi.Services;

// Strongly typed "Jwt" configuration section, bound once at startup and read through IOptions<JwtOptions>.
// A record with init-only properties: the configuration binder fills it, and nothing can change it afterwards.
public sealed record JwtOptions
{
    public const string SectionName = "Jwt";

    // HS256 signing key, at least 32 bytes. Supplied through user-secrets or an environment
    // variable (Jwt__SigningKey); never stored in appsettings*.json.
    public string SigningKey { get; init; } = string.Empty;

    public string Issuer { get; init; } = string.Empty;

    public string Audience { get; init; } = string.Empty;

    // Written as "hh:mm:ss" in configuration, for example "00:15:00".
    public TimeSpan AccessTokenLifetime { get; init; } = TimeSpan.FromMinutes(15);

    // Written as "d.hh:mm:ss" in configuration, for example "7.00:00:00".
    public TimeSpan RefreshTokenLifetime { get; init; } = TimeSpan.FromDays(7);
}
