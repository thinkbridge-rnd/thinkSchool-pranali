using Microsoft.Extensions.Options;
using QuotesApi.Models;
using QuotesApi.Repositories;
using BCryptNet = BCrypt.Net.BCrypt;

namespace QuotesApi.Services;

public class AuthService(
    IUserRepository users,
    IRefreshTokenRepository refreshTokens,
    ITokenService tokens,
    IClock clock,
    IOptions<JwtSettings> options,
    ILogger<AuthService> logger) : IAuthService
{
    // Checked when the email is unknown, so a missing user takes as long as a wrong password.
    private static readonly string DummyHash = BCryptNet.HashPassword("not-a-real-password");

    private static readonly EventId RefreshTokenReuseEvent =
        new(4001, "RefreshTokenReuseDetected");

    private readonly JwtSettings _settings = options.Value;

    public async Task<TokenResult?> LoginAsync(
        string email, string password, CancellationToken cancellationToken)
    {
        var user = await users.GetByEmailAsync(
            User.NormalizeEmail(email), cancellationToken);

        var passwordMatches = BCryptNet.Verify(
            password, user?.PasswordHash ?? DummyHash);

        if (user is null || !passwordMatches)
        {
            logger.LogWarning("Failed login attempt");
            return null;
        }

        var result = tokens.CreateTokens(user);

        await refreshTokens.AddAsync(
            NewRefreshToken(user.Id, Guid.NewGuid(), result.RefreshToken, clock.UtcNow),
            cancellationToken);

        logger.LogInformation("User {UserId} logged in", user.Id);

        return result;
    }

    public async Task<TokenResult?> RefreshAsync(
        string refreshToken, CancellationToken cancellationToken)
    {
        var stored = await refreshTokens.GetByHashAsync(
            TokenHasher.Hash(refreshToken), cancellationToken);

        if (stored is null)
        {
            logger.LogWarning("Refresh attempted with an unknown token");
            return null;
        }

        var now = clock.UtcNow;

        if (stored.RevokedAt is not null)
        {
            // A token that was already replaced is being used again: treat it as leaked.
            if (stored.ReplacedByToken is not null)
                await RevokeFamilyAfterReuseAsync(stored, now, cancellationToken);

            return null;
        }

        if (stored.ExpiresAt <= now)
            return null;

        var user = await users.GetByIdAsync(stored.UserId, cancellationToken);
        if (user is null)
            return null;

        var result = tokens.CreateTokens(user);

        var rotated = await refreshTokens.RotateAsync(
            stored,
            NewRefreshToken(user.Id, stored.FamilyId, result.RefreshToken, now),
            now,
            cancellationToken);

        // Another request rotated this token first, so it is being used twice:
        // the same policy as reusing a replaced token.
        if (!rotated)
        {
            await RevokeFamilyAfterReuseAsync(stored, now, cancellationToken);
            return null;
        }

        return result;
    }

    public async Task LogoutAsync(
        string refreshToken, CancellationToken cancellationToken)
    {
        var stored = await refreshTokens.GetByHashAsync(
            TokenHasher.Hash(refreshToken), cancellationToken);

        if (stored is null)
            return;

        // Revoking the whole family also ends any newer token rotated from this one.
        await refreshTokens.RevokeFamilyAsync(
            stored.FamilyId, clock.UtcNow, cancellationToken);

        logger.LogInformation("User {UserId} logged out", stored.UserId);
    }

    private async Task RevokeFamilyAfterReuseAsync(
        RefreshToken stored, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await refreshTokens.RevokeFamilyAsync(stored.FamilyId, now, cancellationToken);

        logger.LogWarning(
            RefreshTokenReuseEvent,
            "SECURITY: replaced refresh token reused for user {UserId}, family {FamilyId}. " +
            "The whole token family was revoked.",
            stored.UserId, stored.FamilyId);
    }

    private RefreshToken NewRefreshToken(
        int userId, Guid familyId, string rawToken, DateTimeOffset now) => new()
    {
        UserId = userId,
        FamilyId = familyId,
        TokenHash = TokenHasher.Hash(rawToken),
        CreatedAt = now,
        ExpiresAt = now.AddDays(_settings.RefreshTokenDays)
    };
}
