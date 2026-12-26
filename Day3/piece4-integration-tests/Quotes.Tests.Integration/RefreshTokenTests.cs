using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

public class RefreshTokenTests
{
    [Fact]
    public async Task Refresh_ReusedRotatedToken_Returns401AndRevokesNewerToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var oldToken = await LoginAsync(client);
        var newToken = await RotateAsync(client, oldToken);

        // Act
        var reuse = await RefreshAsync(client, oldToken);
        var afterReuse = await RefreshAsync(client, newToken);

        // Assert
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        afterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_AlreadyRotatedToken_Returns204AndRevokesNewerToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var oldToken = await LoginAsync(client);
        var newToken = await RotateAsync(client, oldToken);

        // Act
        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = oldToken });
        var afterLogout = await RefreshAsync(client, newToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Rotate_SameTokenTwice_OnlyFirstSucceeds()
    {
        // Arrange: two scopes, like two requests, both read the token before either rotates it.
        await using var factory = new QuotesApiFactory();
        await LoginAsync(factory.CreateClient());

        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var firstRead = await ReadOnlyTokenAsync(firstScope.ServiceProvider);
        var secondRead = await ReadOnlyTokenAsync(secondScope.ServiceProvider);

        // Act
        var first = await firstScope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>()
            .RotateAsync(firstRead, Replacement(firstRead, "first"), factory.Clock.UtcNow, default);
        var second = await secondScope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>()
            .RotateAsync(secondRead, Replacement(secondRead, "second"), factory.Clock.UtcNow, default);

        // Assert
        first.Should().BeTrue();
        second.Should().BeFalse();

        var stored = await ReadAllTokensAsync(factory.Services);
        stored.Should().HaveCount(2, "the original and one replacement");
        stored.Should().ContainSingle(t => t.RevokedAt == null)
            .Which.TokenHash.Should().Be("first");
    }

    [Fact]
    public async Task Refresh_AnotherRequestRotatesFirst_Returns401AndRevokesFamily()
    {
        // Arrange: the repository is replaced so a rival always rotates the token first.
        await using var factory = new QuotesApiFactory();
        await using var racingFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IRefreshTokenRepository>();
                services.AddScoped<IRefreshTokenRepository, RivalWinsRepository>();
            }));
        var client = racingFactory.CreateClient();
        var token = await LoginAsync(client);

        // Act
        var response = await RefreshAsync(client, token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var stored = await ReadAllTokensAsync(racingFactory.Services);
        stored.Should().HaveCount(2, "the original and the rival's replacement");
        stored.Should().OnlyContain(t => t.RevokedAt != null);
    }

    private static async Task<string> LoginAsync(HttpClient client)
    {
        var body = await ApiTestHelpers.LoginAsSeedUserAndReadTokensAsync(client);
        return body.GetProperty("refresh_token").GetString()!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    // A refresh that must succeed; returns the new refresh token.
    private static async Task<string> RotateAsync(HttpClient client, string refreshToken)
    {
        var response = await RefreshAsync(client, refreshToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("refresh_token").GetString()!;
    }

    private static Task<RefreshToken> ReadOnlyTokenAsync(IServiceProvider services) =>
        services.GetRequiredService<QuotesDbContext>().RefreshTokens.AsNoTracking().SingleAsync();

    private static async Task<List<RefreshToken>> ReadAllTokensAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .RefreshTokens.AsNoTracking().ToListAsync();
    }

    private static RefreshToken Replacement(RefreshToken current, string tokenHash) => new()
    {
        UserId = current.UserId,
        FamilyId = current.FamilyId,
        TokenHash = tokenHash,
        CreatedAt = current.CreatedAt,
        ExpiresAt = current.ExpiresAt
    };

    // The real repository, except that another rotation slips in just before each one.
    private sealed class RivalWinsRepository(QuotesDbContext db) : IRefreshTokenRepository
    {
        private readonly RefreshTokenRepository _real = new(db);

        public Task AddAsync(RefreshToken token, CancellationToken cancellationToken) =>
            _real.AddAsync(token, cancellationToken);

        public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
            _real.GetByHashAsync(tokenHash, cancellationToken);

        public async Task<bool> RotateAsync(
            RefreshToken current, RefreshToken replacement,
            DateTimeOffset now, CancellationToken cancellationToken)
        {
            var rivalWon = await _real.RotateAsync(
                current, Replacement(current, "rival"), now, cancellationToken);
            rivalWon.Should().BeTrue();

            return await _real.RotateAsync(current, replacement, now, cancellationToken);
        }

        public Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
            _real.RevokeFamilyAsync(familyId, now, cancellationToken);
    }
}
