namespace QuotesApi.Models;

public class RefreshToken
{
    public int Id { get; set; }

    public int UserId { get; set; }

    // Shared by every token issued from one login, so a leaked chain can be revoked together.
    public Guid FamilyId { get; set; }

    // SHA-256 hash (hex) of the token; the raw token is never stored.
    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    // Hash of the token that replaced this one when it was rotated.
    public string? ReplacedByToken { get; set; }
}
