using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using Xunit;

namespace QuotesApi.Tests;

// Sends real HTTP requests through the login, refresh, logout and authorization pipeline.
// xUnit creates a new instance per test, so every test gets its own host and in-memory database.
public class AuthTests : IAsyncLifetime
{
    private const string Email = "tester@example.com";
    private const string Password = "Test-Password-123";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    // Tokens are issued with this clock; JWT validation still uses the real time.
    private readonly FakeClock _clock = new(DateTimeOffset.UtcNow);

    // Collects the API's log entries so a test can check the security event.
    private readonly LogCollector _logs = new();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Test-only key and user; the startup seed creates the user in the in-memory database.
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "test-only-signing-key-for-quotesapi-tests-0123456789",
                    ["Seed:Email"] = Email,
                    ["Seed:Password"] = Password
                }));
            builder.ConfigureLogging(logging => logging.AddProvider(_logs));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<QuotesDbContext>();
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(_connection));
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
            });
        });
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task LoginWithValidCredentialsReturnsTokenPair()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, body.GetProperty("access_token").GetString()!.Split('.').Length);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("refresh_token").GetString()));
        Assert.Equal(15 * 60, body.GetProperty("expires_in").GetInt32());
    }

    [Theory]
    [InlineData(Email, "wrong-password")]
    [InlineData("nobody@example.com", Password)]
    public async Task WrongPasswordAndUnknownEmailGetTheSame401(string email, string password)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Invalid email or password.", body.GetProperty("title").GetString());
    }

    [Fact]
    public async Task LoginEmailIsCaseInsensitive()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = "Tester@Example.COM", password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreatingOrDeletingQuoteWithoutTokenReturns401()
    {
        var post = await _client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Hello" });
        var delete = await _client.DeleteAsync("/api/quotes/1");

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);
        Assert.Equal("Bearer", Assert.Single(post.Headers.WwwAuthenticate).Scheme);
    }

    [Fact]
    public async Task ValidTokenCanCreateAndDeleteWhileReadsStayPublic()
    {
        var tokens = await LoginAsync();

        var created = await SendWithTokenAsync(
            HttpMethod.Post, "/api/quotes", tokens.Access, new { author = "Ada", text = "Hello" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // The read endpoints are called without a token.
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/quotes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/quotes?page=1&size=10")).StatusCode);

        var deleted = await SendWithTokenAsync(HttpMethod.Delete, $"/api/quotes/{id}", tokens.Access);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task ExpiredAccessTokenReturns401WithInvalidTokenHeader()
    {
        // Issued 20 minutes ago with a 15-minute lifetime, so it expired 5 minutes ago.
        _clock.UtcNow = DateTimeOffset.UtcNow.AddMinutes(-20);
        var tokens = await LoginAsync();

        var response = await SendWithTokenAsync(
            HttpMethod.Post, "/api/quotes", tokens.Access, new { author = "Ada", text = "Hello" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var header = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", header.Scheme);
        Assert.Contains("error=\"invalid_token\"", header.Parameter);
        Assert.Contains("expired", header.Parameter);
    }

    [Fact]
    public async Task RefreshReturnsNewWorkingTokenPair()
    {
        var first = await LoginAsync();

        var response = await RefreshAsync(first.Refresh);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var second = await ReadTokensAsync(response);
        Assert.NotEqual(first.Refresh, second.Refresh);
        var created = await SendWithTokenAsync(
            HttpMethod.Post, "/api/quotes", second.Access, new { author = "Ada", text = "Hello" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task ReusingRotatedRefreshTokenIsRejectedAndRevokesWholeFamily()
    {
        var first = await LoginAsync();
        var second = await ReadTokensAsync(await RefreshAsync(first.Refresh));

        var reuse = await RefreshAsync(first.Refresh);
        var afterReuse = await RefreshAsync(second.Refresh);

        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        // The second token was valid until the reuse; now its whole family is revoked.
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
        var stored = await ReadStoredTokensAsync();
        Assert.Equal(2, stored.Count);
        Assert.Single(stored.Select(t => t.FamilyId).Distinct());
        Assert.All(stored, t => Assert.NotNull(t.RevokedAt));

        // Exactly one security event, for the reuse, without either raw token.
        var securityEvent = Assert.Single(_logs.Entries, e => e.EventId.Id == 4001);
        Assert.Equal("RefreshTokenReuseDetected", securityEvent.EventId.Name);
        Assert.Equal(LogLevel.Warning, securityEvent.Level);
        Assert.StartsWith("SECURITY:", securityEvent.Message);
        Assert.DoesNotContain(first.Refresh, securityEvent.Message);
        Assert.DoesNotContain(second.Refresh, securityEvent.Message);
    }

    [Fact]
    public async Task LogoutWithRotatedTokenRevokesWholeFamily()
    {
        var first = await LoginAsync();
        var second = await ReadTokensAsync(await RefreshAsync(first.Refresh));

        // Log out with the older, already-rotated token.
        var logout = await _client.PostAsJsonAsync(
            "/api/auth/logout", new { refresh_token = first.Refresh });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        // Checked before refreshing again, so the logout alone revoked the newer token.
        var stored = await ReadStoredTokensAsync();
        Assert.Equal(2, stored.Count);
        Assert.Single(stored.Select(t => t.FamilyId).Distinct());
        Assert.All(stored, t => Assert.NotNull(t.RevokedAt));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(second.Refresh)).StatusCode);
    }

    [Fact]
    public async Task ConcurrentRotationOfSameTokenSucceedsOnlyOnce()
    {
        var tokens = await LoginAsync();
        var hash = TokenHasher.Hash(tokens.Refresh);

        // Two requests, each with its own DbContext, both read the token while it is active.
        using var scopeA = _factory.Services.CreateScope();
        using var scopeB = _factory.Services.CreateScope();
        var repositoryA = scopeA.ServiceProvider.GetRequiredService<IRefreshTokenRepository>();
        var repositoryB = scopeB.ServiceProvider.GetRequiredService<IRefreshTokenRepository>();
        var tokenA = await repositoryA.GetByHashAsync(hash, CancellationToken.None);
        var tokenB = await repositoryB.GetByHashAsync(hash, CancellationToken.None);
        Assert.Null(tokenA!.RevokedAt);
        Assert.Null(tokenB!.RevokedAt);

        var now = _clock.UtcNow;
        var firstRotation = await repositoryA.RotateAsync(
            tokenA, Replacement(tokenA, "replacement-a", now), now, CancellationToken.None);
        var secondRotation = await repositoryB.RotateAsync(
            tokenB, Replacement(tokenB, "replacement-b", now), now, CancellationToken.None);

        Assert.True(firstRotation);
        Assert.False(secondRotation);
        var stored = await ReadStoredTokensAsync();
        Assert.Equal(2, stored.Count);
        var original = Assert.Single(stored, t => t.TokenHash == hash);
        Assert.Equal(TokenHasher.Hash("replacement-a"), original.ReplacedByToken);
        Assert.DoesNotContain(stored, t => t.TokenHash == TokenHasher.Hash("replacement-b"));
    }

    [Fact]
    public async Task LogoutRevokesRefreshToken()
    {
        var tokens = await LoginAsync();

        var logout = await _client.PostAsJsonAsync(
            "/api/auth/logout", new { refresh_token = tokens.Refresh });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.Refresh)).StatusCode);
    }

    [Fact]
    public async Task RefreshTokenWorksUntilItsSevenDaysAreUp()
    {
        var issuedAt = _clock.UtcNow;
        var beforeExpiry = await LoginAsync();
        var atExpiry = await LoginAsync();

        _clock.UtcNow = issuedAt.AddDays(7).AddSeconds(-1);
        var stillValid = await RefreshAsync(beforeExpiry.Refresh);
        _clock.UtcNow = issuedAt.AddDays(7);
        var expired = await RefreshAsync(atExpiry.Refresh);

        Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    private async Task<(string Access, string Refresh)> LoginAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });
        response.EnsureSuccessStatusCode();
        return await ReadTokensAsync(response);
    }

    private static async Task<(string Access, string Refresh)> ReadTokensAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    private Task<HttpResponseMessage> SendWithTokenAsync(
        HttpMethod method, string path, string accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return _client.SendAsync(request);
    }

    private async Task<List<RefreshToken>> ReadStoredTokensAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.RefreshTokens.ToListAsync();
    }

    private static RefreshToken Replacement(
        RefreshToken current, string rawToken, DateTimeOffset now) => new()
    {
        UserId = current.UserId,
        FamilyId = current.FamilyId,
        TokenHash = TokenHasher.Hash(rawToken),
        CreatedAt = now,
        ExpiresAt = now.AddDays(7)
    };

    private sealed class FakeClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed record LogEntry(LogLevel Level, EventId EventId, string Message);

    private sealed class LogCollector : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Collector(Entries);

        public void Dispose()
        {
        }

        private sealed class Collector(ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(logLevel, eventId, formatter(state, exception)));
        }
    }
}
