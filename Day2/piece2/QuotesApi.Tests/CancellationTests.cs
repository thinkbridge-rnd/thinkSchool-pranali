using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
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
    [Fact]
    public async Task CancellingRequestStopsCollectionCreation()
    {
        using var testTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(testTimeout.Token);
        var repository = new BlockingCollectionRepository();

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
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
        using var cancellation = new CancellationTokenSource();

        try
        {
            var request = client.PostAsJsonAsync(
                "/api/collections",
                new { name = "Favorites", ownerId = 1 },
                cancellation.Token);

            await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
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

        public async Task<Collection> AddAsync(Collection collection, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try
            {
                await Release.Task.WaitAsync(cancellationToken);
                Completed = true;
                return collection;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
        }

        public Task<Collection?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task UpdateAsync(Collection collection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
