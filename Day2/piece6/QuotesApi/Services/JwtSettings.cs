namespace QuotesApi.Services;

public class JwtSettings
{
    public const string SectionName = "Jwt";

    // 256-bit signing key; supplied through user-secrets or an environment variable, never committed.
    public string Key { get; set; } = string.Empty;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 7;
}
