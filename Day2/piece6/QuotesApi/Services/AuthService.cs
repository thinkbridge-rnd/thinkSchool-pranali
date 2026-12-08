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
        var now = clock.UtcNow;

        await refreshTokens.AddAsync(new RefreshToken
        {
            UserId = user.Id,
            FamilyId = Guid.NewGuid(),
            TokenHash = TokenHasher.Hash(result.RefreshToken),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_settings.RefreshTokenDays)
        }, cancellationToken);

        logger.LogInformation("User {UserId} logged in", user.Id);

        return result;
    }
}
