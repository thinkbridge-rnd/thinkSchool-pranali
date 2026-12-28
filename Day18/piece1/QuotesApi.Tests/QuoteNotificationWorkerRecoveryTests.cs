using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuotesApi.BackgroundJobs;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

public sealed class QuoteNotificationWorkerRecoveryTests
{
    private const int MissingQuoteId = 2;

    private readonly RecordingLogger<QuoteNotificationWorker> _logger = new();

    [Fact]
    public async Task A_job_for_a_missing_quote_is_skipped_and_the_next_jobs_still_run()
    {
        var sender = new FakeSender { SignalOnSentId = 3 };

        await RunJobsAsync(sender, 1, MissingQuoteId, 3);

        Assert.Equal([1, 3], sender.Started);
        Assert.Equal([1, 3], sender.Sent);
        var warning = Assert.Single(_logger.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal<object?>(MissingQuoteId, warning.QuoteId);
        Assert.Null(warning.Exception);
    }

    [Fact]
    public async Task A_cancellation_that_is_not_shutdown_counts_as_a_failed_job()
    {
        // As when the sender's own time limit expires: the worker's job token is not cancelled.
        var sender = new FakeSender((quote, _) => quote.Id == 1
            ? Task.FromCanceled(new CancellationToken(canceled: true))
            : Task.CompletedTask)
        {
            SignalOnSentId = 3
        };

        await RunJobsAsync(sender, 1, 3);

        Assert.Equal([1, 3], sender.Started);
        Assert.Equal([3], sender.Sent);
        var error = Assert.Single(_logger.Entries, entry => entry.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Equal<object?>(1, error.QuoteId);
        Assert.IsAssignableFrom<OperationCanceledException>(error.Exception);
    }

    // Queues the jobs, runs a worker until the sender signals, then stops it.
    private async Task RunJobsAsync(FakeSender sender, params int[] quoteIds)
    {
        var queue = new BackgroundJobQueue();
        foreach (var id in quoteIds)
            Assert.True(queue.TryEnqueue(new QuoteCreatedJob(id)));

        await using var services = new ServiceCollection()
            .AddScoped<IQuoteRepository, RepositoryWithOneMissingQuote>()
            .AddSingleton<IQuoteNotificationSender>(sender)
            .BuildServiceProvider(validateScopes: true);
        using var worker = new QuoteNotificationWorker(
            queue, services.GetRequiredService<IServiceScopeFactory>(), _logger);

        await worker.StartAsync(CancellationToken.None);
        await sender.Signalled.Task.WaitAsync(Wait.Limit);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
    }

    // Like FakeQuoteRepository, except that one quote does not exist.
    private sealed class RepositoryWithOneMissingQuote : IQuoteRepository
    {
        private readonly FakeQuoteRepository _existing = new();

        public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
            id == MissingQuoteId
                ? Task.FromResult<Quote?>(null)
                : _existing.GetByIdAsync(id, cancellationToken);

        public Task<List<Quote>> GetQuotesAsync(int page, int size, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
