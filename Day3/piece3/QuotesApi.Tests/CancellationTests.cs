using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Middleware;
using QuotesApi.Models;
using QuotesApi.Repositories;
using Xunit;

namespace QuotesApi.Tests;

public class CancellationTests
{
    // Each case blocks in the first repository call its endpoint makes:
    // create -> AddAsync; add-item and remove-item -> GetByIdAsync.
    [Theory]
    [InlineData("POST", "/api/collections", """{"name":"Favorites","ownerId":1}""", nameof(ICollectionRepository.AddAsync))]
    [InlineData("POST", "/api/collections/1/items", """{"quoteId":1}""", nameof(ICollectionRepository.GetByIdAsync))]
    [InlineData("DELETE", "/api/collections/1/items/1", null, nameof(ICollectionRepository.GetByIdAsync))]
    public async Task CancellingRequestStopsCollectionOperation(
        string method, string path, string? body, string expectedRepositoryCall)
    {
        using var testTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(testTimeout.Token);
        var repository = new BlockingCollectionRepository();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // The API refuses to start without a signing key. This test-only key means
            // the test host does not depend on the developer's user-secrets.
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = QuotesApiFactory.Key,
                    ["Jwt:Issuer"] = QuotesApiFactory.Issuer,
                    ["Jwt:Audience"] = QuotesApiFactory.Audience
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<QuotesDbContext>();
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();
                services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(connection));
                services.RemoveAll<ICollectionRepository>();
                services.AddSingleton<ICollectionRepository>(repository);
            });
        });
        using var client = factory.CreateClient();
        // The collection routes need quotes.write; the cancellation is what this test checks.
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", TestTokens.Create("1", "quotes.write"));
        using var cancellation = new CancellationTokenSource();

        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(method), path);
            if (body is not null)
            {
                message.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            }

            var request = client.SendAsync(message, cancellation.Token);

            await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(expectedRepositoryCall, repository.BlockedCall);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            await repository.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(repository.Completed);
        }
        finally
        {
            repository.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task MiddlewarePropagatesRequestCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        var middleware = new ExceptionMiddleware(
            _ => Task.FromCanceled(cancellation.Token),
            NullLogger<ExceptionMiddleware>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => middleware.InvokeAsync(context));
    }

    [Fact]
    public async Task MiddlewareStillReturns500ForUnexpectedErrors()
    {
        var context = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;
        var middleware = new ExceptionMiddleware(
            _ => Task.FromException(new InvalidOperationException("Unexpected error")),
            NullLogger<ExceptionMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }

    private sealed class BlockingCollectionRepository : ICollectionRepository
    {
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Completed { get; private set; }
        public string? BlockedCall { get; private set; }

        public async Task<Collection> AddAsync(Collection collection, CancellationToken cancellationToken)
        {
            await BlockUntilReleasedOrCancelledAsync(nameof(AddAsync), cancellationToken);
            return collection;
        }

        public async Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken)
        {
            await BlockUntilReleasedOrCancelledAsync(nameof(GetByIdAsync), cancellationToken);
            return null;
        }

        // Waits until the test either releases it or cancels the request's token.
        private async Task BlockUntilReleasedOrCancelledAsync(
            string call, CancellationToken cancellationToken)
        {
            BlockedCall = call;
            Started.TrySetResult();
            try
            {
                await Release.Task.WaitAsync(cancellationToken);
                Completed = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
        }

        public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
