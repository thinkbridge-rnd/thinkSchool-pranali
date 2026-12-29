using System.Diagnostics;
using Microsoft.Extensions.Options;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Telemetry;
using BCryptNet = BCrypt.Net.BCrypt;

namespace QuotesApi.Services;

public class AuthService(
    IUserRepository users,
    IRefreshTokenRepository refreshTokens,
    ITokenService tokens,
    IClock clock,
    IOptions<JwtSettings> options,
    ILogger<AuthService> logger,
    QuotesApiTelemetry telemetry) : IAuthService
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
        // One span for the whole refresh. Tags hold only the user id and the outcome:
        // never the refresh token, its hash, the new tokens or any other secret.
        using var activity = telemetry.ActivitySource.StartActivity("auth.refresh_token");

        var stored = await refreshTokens.GetByHashAsync(
            TokenHasher.Hash(refreshToken), cancellationToken);

        if (stored is null)
        {
            activity?.SetTag("outcome", "unknown_token");
            logger.LogWarning("Refresh attempted with an unknown token");
            return null;
        }

        activity?.SetTag("user.id", stored.UserId.ToString());

        var now = clock.UtcNow;

        if (stored.RevokedAt is not null)
        {
            // A token that was already replaced is being used again: treat it as leaked.
            if (stored.ReplacedByToken is not null)
            {
                // Not cancellable: a client that disconnects must not stop the revocation.
                await refreshTokens.RevokeFamilyAsync(
                    stored.FamilyId, now, CancellationToken.None);

                activity?.SetTag("outcome", "reuse_detected");
                activity?.AddEvent(new ActivityEvent("refresh_token.family_revoked"));

                logger.LogWarning(
                    RefreshTokenReuseEvent,
                    "SECURITY: replaced refresh token reused for user {UserId}, family {FamilyId}. " +
                    "The whole token family was revoked.",
                    stored.UserId, stored.FamilyId);
            }
            else
            {
                activity?.SetTag("outcome", "revoked");
            }

            return null;
        }

        if (stored.ExpiresAt <= now)
        {
            activity?.SetTag("outcome", "expired");
            return null;
        }

        var user = await users.GetByIdAsync(stored.UserId, cancellationToken);
        if (user is null)
        {
            activity?.SetTag("outcome", "user_not_found");
            return null;
        }

        var result = tokens.CreateTokens(user);

        var rotated = await refreshTokens.RotateAsync(
            stored,
            NewRefreshToken(user.Id, stored.FamilyId, result.RefreshToken, now),
            now,
            cancellationToken);

        if (!rotated)
        {
            // The token was revoked after we read it. Read it again to see why. From here on
            // nothing is cancellable: a client that disconnects must not stop the revocation.
            var latest = await refreshTokens.GetByHashAsync(
                stored.TokenHash, CancellationToken.None);

            // Revoked but never replaced: a logout got there first, so nobody reused it.
            if (latest?.ReplacedByToken is null)
            {
                activity?.SetTag("outcome", "revoked");
                return null;
            }

            // Replaced: another request used the same token, which is reuse.
            await refreshTokens.RevokeFamilyAsync(
                stored.FamilyId, now, CancellationToken.None);

            activity?.SetTag("outcome", "reuse_detected");
            activity?.AddEvent(new ActivityEvent("refresh_token.family_revoked"));

            logger.LogWarning(
                RefreshTokenReuseEvent,
                "SECURITY: refresh token used concurrently for user {UserId}, family {FamilyId}. " +
                "The whole token family was revoked.",
                stored.UserId, stored.FamilyId);

            return null;
        }

        activity?.SetTag("outcome", "rotated");
        return result;
    }

    public async Task LogoutAsync(
        string refreshToken, CancellationToken cancellationToken)
    {
        var stored = await refreshTokens.GetByHashAsync(
            TokenHasher.Hash(refreshToken), cancellationToken);

        if (stored is null)
            return;

        // The whole family, so logging out with an old token also ends the newer one.
        await refreshTokens.RevokeFamilyAsync(
            stored.FamilyId, clock.UtcNow, cancellationToken);

        logger.LogInformation("User {UserId} logged out", stored.UserId);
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
