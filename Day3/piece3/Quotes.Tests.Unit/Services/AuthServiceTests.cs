using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quotes.Tests.Unit.Support;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class AuthServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static readonly JwtSettings Settings = new()
    {
        Key = "unit-test-signing-key-that-is-at-least-32-bytes-long!",
        Issuer = "QuotesApi",
        Audience = "QuotesApiClients",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 7
    };

    [Fact]
    public async Task RefreshAsync_UnknownToken_ReturnsNull()
    {
        // Arrange
        var users = Substitute.For<IUserRepository>();
        var refreshTokens = Substitute.For<IRefreshTokenRepository>();
        var tokens = Substitute.For<ITokenService>();
        refreshTokens.GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<RefreshToken?>(null));
        var service = CreateService(users, refreshTokens, tokens);

        // Act
        var result = await service.RefreshAsync("unknown-token", CancellationToken.None);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task RefreshAsync_ExpiredToken_ReturnsNull()
    {
        // Arrange
        var users = Substitute.For<IUserRepository>();
        var refreshTokens = Substitute.For<IRefreshTokenRepository>();
        var tokens = Substitute.For<ITokenService>();
        var expired = new RefreshToken
        {
            UserId = 1,
            FamilyId = Guid.NewGuid(),
            CreatedAt = Now.AddDays(-8),
            ExpiresAt = Now.AddMinutes(-1)
        };
        refreshTokens.GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<RefreshToken?>(expired));
        var service = CreateService(users, refreshTokens, tokens);

        // Act
        var result = await service.RefreshAsync("expired-token", CancellationToken.None);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task RefreshAsync_ActiveToken_RotatesAndReturnsNewTokens()
    {
        // Arrange
        var users = Substitute.For<IUserRepository>();
        var refreshTokens = Substitute.For<IRefreshTokenRepository>();
        var tokens = Substitute.For<ITokenService>();
        var active = new RefreshToken
        {
            UserId = 1,
            FamilyId = Guid.NewGuid(),
            CreatedAt = Now.AddMinutes(-1),
            ExpiresAt = Now.AddDays(7)
        };
        var user = new User { Id = 1, Email = "bob@example.com" };
        refreshTokens.GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<RefreshToken?>(active));
        users.GetByIdAsync(1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<User?>(user));
        tokens.CreateTokens(user).Returns(new TokenResult("new-access", "new-refresh", 900));
        // The atomic rotation reports whether this request won the race; true means it did.
        refreshTokens.RotateAsync(active, Arg.Any<RefreshToken>(), Now, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        var service = CreateService(users, refreshTokens, tokens);

        // Act
        var result = await service.RefreshAsync("active-token", CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result!.AccessToken.Should().Be("new-access");
        result.RefreshToken.Should().Be("new-refresh");
        await refreshTokens.Received(1).RotateAsync(
            active, Arg.Any<RefreshToken>(), Now, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefreshAsync_ReusedReplacedToken_RevokesWholeFamilyAndReturnsNull()
    {
        // Arrange
        var users = Substitute.For<IUserRepository>();
        var refreshTokens = Substitute.For<IRefreshTokenRepository>();
        var tokens = Substitute.For<ITokenService>();
        var familyId = Guid.NewGuid();
        var replaced = new RefreshToken
        {
            UserId = 1,
            FamilyId = familyId,
            CreatedAt = Now.AddMinutes(-10),
            ExpiresAt = Now.AddDays(7),
            RevokedAt = Now.AddMinutes(-5),
            ReplacedByToken = "hash-of-newer-token"
        };
        refreshTokens.GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<RefreshToken?>(replaced));
        var service = CreateService(users, refreshTokens, tokens);

        // Act
        var result = await service.RefreshAsync("replaced-token", CancellationToken.None);

        // Assert
        result.Should().BeNull();
        await refreshTokens.Received(1).RevokeFamilyAsync(
            familyId, Now, Arg.Any<CancellationToken>());
    }

    private static AuthService CreateService(
        IUserRepository users, IRefreshTokenRepository refreshTokens, ITokenService tokens) =>
        new(users, refreshTokens, tokens, new FakeClock(Now),
            Options.Create(Settings), NullLogger<AuthService>.Instance);
}
