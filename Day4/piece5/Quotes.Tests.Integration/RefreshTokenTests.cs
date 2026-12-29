using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quotes.Tests.Integration.Support;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class RefreshTokenTests
{
    private readonly SqlServerFixture _sql;

    public RefreshTokenTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task Refresh_ValidToken_RevokesOldTokenAndAddsOneActiveReplacement()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var oldToken = await LoginAsync(client);

        // Act
        await RotateAsync(client, oldToken);

        // Assert
        var stored = await ReadAllTokensAsync(factory.Services);
        stored.Should().HaveCount(2);
        var replaced = stored.Should().ContainSingle(t => t.RevokedAt != null).Subject;
        var active = stored.Should().ContainSingle(t => t.RevokedAt == null).Subject;
        replaced.ReplacedByToken.Should().Be(active.TokenHash);
        active.FamilyId.Should().Be(replaced.FamilyId);
    }

    [Fact]
    public async Task Refresh_ReusedRotatedToken_Returns401AndRevokesNewerToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var oldToken = await LoginAsync(client);
        var newToken = await RotateAsync(client, oldToken);

        // Act
        var reuse = await RefreshAsync(client, oldToken);
        var afterReuse = await RefreshAsync(client, newToken);

        // Assert
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        afterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ReadAllTokensAsync(factory.Services)).Should().OnlyContain(t => t.RevokedAt != null);
    }

    [Fact]
    public async Task Logout_AlreadyRotatedToken_Returns204AndRevokesNewerToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var oldToken = await LoginAsync(client);
        var newToken = await RotateAsync(client, oldToken);

        // Act
        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = oldToken });
        var afterLogout = await RefreshAsync(client, newToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ReadAllTokensAsync(factory.Services)).Should().OnlyContain(t => t.RevokedAt != null);
    }

    [Fact]
    public async Task Rotate_SameTokenReadTwice_OnlyFirstSucceeds()
    {
        // Arrange: two scopes, like two requests, both read the token before either rotates it.
        await using var factory = new QuotesApiFactory(_sql);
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
    public async Task Refresh_TwoCompetingRequests_OneSucceedsAndFamilyIsRevoked()
    {
        // Arrange: both requests are held until each has read the unused token,
        // so SQL Server, not request timing, decides which one rotates it.
        await using var factory = new QuotesApiFactory(_sql);
        var gate = new ReadGate(readers: 2);
        await using var gatedFactory = WithReadHook(factory, gate.ArriveAsync);
        var client = gatedFactory.CreateClient();
        var token = await LoginAsync(client);

        // Act
        var responses = await Task.WhenAll(RefreshAsync(client, token), RefreshAsync(client, token));

        // Assert
        responses.Select(r => r.StatusCode).Should()
            .BeEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized });

        var stored = await ReadAllTokensAsync(gatedFactory.Services);
        stored.Should().HaveCount(2, "the original and the winner's replacement only");
        stored.Should().OnlyContain(t => t.RevokedAt != null);

        // This is real reuse, so it is reported, once.
        factory.LogSink.ApplicationEventsFor("/api/auth/refresh")
            .Should().ContainSingle(e => e.MessageTemplate.Text.StartsWith("SECURITY:"));

        // The winner's new token belongs to the revoked family, so it no longer works.
        var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        var winnerToken = (await winner.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refresh_token").GetString()!;
        (await RefreshAsync(client, winnerToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_WhileRefreshIsInFlight_RefreshFailsWithoutReuseWarning()
    {
        // Arrange: the refresh stops after reading the token as unused, and logout runs meanwhile.
        await using var factory = new QuotesApiFactory(_sql);
        var pause = new FirstReadPause();
        await using var pausedFactory = WithReadHook(factory, pause.ArriveAsync);
        var client = pausedFactory.CreateClient();
        var token = await LoginAsync(client);
        var trace = new TestTrace();

        // Act
        var refresh = client.SendAsync(trace.Request(HttpMethod.Post, "/api/auth/refresh",
            JsonContent.Create(new { refresh_token = token })));
        HttpResponseMessage logout;
        try
        {
            await pause.Reached;
            logout = await LogoutAsync(client, token);
        }
        finally
        {
            pause.Release();
        }

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await refresh).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var stored = (await ReadAllTokensAsync(pausedFactory.Services))
            .Should().ContainSingle("no replacement may be saved").Subject;
        stored.RevokedAt.Should().NotBeNull();
        stored.ReplacedByToken.Should().BeNull();

        // The sink does capture this run's logs, and none of them is a reuse warning.
        factory.LogSink.ApplicationEventsFor("/api/auth/logout")
            .Should().Contain(e => e.MessageTemplate.Text == "User {UserId} logged out");
        factory.LogSink.ApplicationEventsFor("/api/auth/refresh")
            .Should().NotContain(e => e.MessageTemplate.Text.StartsWith("SECURITY:"));

        var span = (await factory.Spans.WaitForTraceAsync(trace.TraceId))
            .Should().ContainSingle(s => s.OperationName == "auth.refresh_token").Subject;
        span.GetTagItem("outcome").Should().Be("revoked");
        span.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Refresh_WhileLogoutIsInFlight_LogoutStillRevokesTheReplacement()
    {
        // Arrange: logout stops after reading the token as unused, and a refresh completes meanwhile.
        await using var factory = new QuotesApiFactory(_sql);
        var pause = new FirstReadPause();
        await using var pausedFactory = WithReadHook(factory, pause.ArriveAsync);
        var client = pausedFactory.CreateClient();
        var token = await LoginAsync(client);

        // Act
        var logout = LogoutAsync(client, token);
        string newToken;
        try
        {
            await pause.Reached;
            newToken = await RotateAsync(client, token);
        }
        finally
        {
            pause.Release();
        }

        // Assert
        (await logout).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var stored = await ReadAllTokensAsync(pausedFactory.Services);
        stored.Should().HaveCount(2);
        stored.Should().OnlyContain(t => t.RevokedAt != null);
        (await RefreshAsync(client, newToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Rotate_UncommittedRotation_HoldsFamilyLockAndRevocationWaits()
    {
        // Arrange: A was rotated to B, so the row being rotated now (B) is not the family's first row (A).
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        await RotateAsync(client, await LoginAsync(client));
        var rows = await ReadAllTokensAsync(factory.Services);
        var first = rows.MinBy(t => t.Id)!;
        var current = rows.Single(t => t.RevokedAt == null);

        var pause = new CommitPause();
        await using var rotatingDb = NewContext(factory.ConnectionString, pause);
        await using var revokingDb = NewContext(factory.ConnectionString);

        // Act: B -> C stops just before commit, then a revocation starts.
        var rotation = new RefreshTokenRepository(rotatingDb)
            .RotateAsync(current, Replacement(current, "third"), factory.Clock.UtcNow, default);
        var revocation = Task.CompletedTask;
        try
        {
            await pause.Reached;
            await AssertRowIsLockedAsync(factory.ConnectionString, first.Id);

            revocation = new RefreshTokenRepository(revokingDb)
                .RevokeFamilyAsync(current.FamilyId, factory.Clock.UtcNow, default);
            await WaitUntilARequestIsBlockedAsync(factory.ConnectionString);
            revocation.IsCompleted.Should().BeFalse();
        }
        finally
        {
            pause.Release();
            await Task.WhenAll(rotation, revocation);
        }

        // Assert: the revocation ran after the commit, so it also revoked the new token.
        (await rotation).Should().BeTrue();
        var stored = await ReadAllTokensAsync(factory.Services);
        stored.Should().HaveCount(3);
        stored.Should().OnlyContain(t => t.RevokedAt != null);
    }

    [Fact]
    public async Task RevokeFamily_UncommittedRevocation_HoldsFamilyLockAndRotationFails()
    {
        // Arrange: A was rotated to B. A rotation of B has read it as unused.
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        await RotateAsync(client, await LoginAsync(client));
        var rows = await ReadAllTokensAsync(factory.Services);
        var first = rows.MinBy(t => t.Id)!;
        var current = rows.Single(t => t.RevokedAt == null);

        var pause = new CommitPause();
        await using var revokingDb = NewContext(factory.ConnectionString, pause);
        await using var rotatingDb = NewContext(factory.ConnectionString);

        // Act: the revocation stops just before commit, then the rotation starts.
        var revocation = new RefreshTokenRepository(revokingDb)
            .RevokeFamilyAsync(current.FamilyId, factory.Clock.UtcNow, default);
        var rotation = Task.FromResult(false);
        try
        {
            await pause.Reached;
            await AssertRowIsLockedAsync(factory.ConnectionString, first.Id);

            rotation = new RefreshTokenRepository(rotatingDb)
                .RotateAsync(current, Replacement(current, "third"), factory.Clock.UtcNow, default);
            await WaitUntilARequestIsBlockedAsync(factory.ConnectionString);
            rotation.IsCompleted.Should().BeFalse();
        }
        finally
        {
            pause.Release();
            await Task.WhenAll(revocation, rotation);
        }

        // Assert: the rotation found B revoked and inserted nothing.
        (await rotation).Should().BeFalse();
        var stored = await ReadAllTokensAsync(factory.Services);
        stored.Should().HaveCount(2);
        stored.Should().OnlyContain(t => t.RevokedAt != null);
    }

    private static SqlServerQuotesDbContext NewContext(
        string connectionString, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SqlServerQuotesDbContext>()
            .UseSqlServer(connectionString)
            .AddInterceptors(interceptors)
            .Options);

    // Tries to lock the row without waiting. SQL Server error 1222 means someone else holds it.
    // Plain SqlClient, so EF does not wrap the error.
    private static async Task AssertRowIsLockedAsync(string connectionString, int id)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT Id FROM RefreshTokens WITH (UPDLOCK, ROWLOCK, NOWAIT) WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);

        var tryLock = () => command.ExecuteScalarAsync();

        (await tryLock.Should().ThrowAsync<SqlException>()).Which.Number.Should().Be(1222);
    }

    // Asks SQL Server until it reports a request in this database waiting on another session.
    private static async Task WaitUntilARequestIsBlockedAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.dm_exec_requests " +
            "WHERE blocking_session_id <> 0 AND database_id = DB_ID()", connection);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
            await Task.Delay(100, timeout.Token);
    }

    private static async Task<string> LoginAsync(HttpClient client)
    {
        var body = await ApiTestHelpers.LoginAsSeedUserAndReadTokensAsync(client);
        return body.GetProperty("refresh_token").GetString()!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    private static Task<HttpResponseMessage> LogoutAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = refreshToken });

    // The real app, except that "afterRead" runs after each refresh-token lookup.
    private static WebApplicationFactory<Program> WithReadHook(
        QuotesApiFactory factory, Func<Task> afterRead) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IRefreshTokenRepository>();
            services.AddScoped<IRefreshTokenRepository>(provider => new GatedRepository(
                provider.GetRequiredService<QuotesDbContext>(), afterRead));
        }));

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

    // Holds a transaction just before it commits, until the test releases it.
    private sealed class CommitPause : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _reached =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            return result;
        }
    }

    // Lets nobody continue until the expected number of requests have read their token.
    private sealed class ReadGate(int readers)
    {
        private readonly TaskCompletionSource _allRead =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;

        public Task ArriveAsync()
        {
            if (Interlocked.Increment(ref _count) == readers)
                _allRead.SetResult();

            // Fails the test instead of hanging if the other request never arrives.
            return _allRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    // Holds only the first token lookup, until the test releases it.
    private sealed class FirstReadPause
    {
        private readonly TaskCompletionSource _reached =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Release() => _released.TrySetResult();

        public Task ArriveAsync()
        {
            if (Interlocked.Increment(ref _reads) != 1)
                return Task.CompletedTask;

            _reached.SetResult();
            return _released.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    // The real repository, except that it runs "afterRead" after reading a token.
    private sealed class GatedRepository(QuotesDbContext db, Func<Task> afterRead) : IRefreshTokenRepository
    {
        private readonly RefreshTokenRepository _real = new(db);

        public Task AddAsync(RefreshToken token, CancellationToken cancellationToken) =>
            _real.AddAsync(token, cancellationToken);

        public async Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken)
        {
            var token = await _real.GetByHashAsync(tokenHash, cancellationToken);
            await afterRead();
            return token;
        }

        public Task<bool> RotateAsync(
            RefreshToken current, RefreshToken replacement,
            DateTimeOffset now, CancellationToken cancellationToken) =>
            _real.RotateAsync(current, replacement, now, cancellationToken);

        public Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
            _real.RevokeFamilyAsync(familyId, now, cancellationToken);
    }
}
