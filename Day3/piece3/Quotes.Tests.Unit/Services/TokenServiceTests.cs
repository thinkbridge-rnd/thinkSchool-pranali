using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Unit.Support;
using QuotesApi.Models;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class TokenServiceTests
{
    [Fact]
    public void CreateTokens_FakeClock_SetsAccessTokenExpiryFromClockTime()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var settings = Options.Create(new JwtSettings
        {
            Key = "unit-test-signing-key-that-is-at-least-32-bytes-long!",
            Issuer = "QuotesApi",
            Audience = "QuotesApiClients",
            AccessTokenMinutes = 15
        });
        var service = new TokenService(settings, clock);
        var user = new User { Id = 7, Email = "bob@example.com" };

        // Act
        var result = service.CreateTokens(user);

        // Assert
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(result.AccessToken);
        jwt.ValidTo.Should().Be(now.AddMinutes(15).UtcDateTime);
    }
}
