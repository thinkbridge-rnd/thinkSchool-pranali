using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.BackgroundJobs;
using QuotesApi.Repositories;

namespace QuotesApi.Tests;

public sealed class QuoteNotificationWorkerTests : IDisposable
{
    private readonly BackgroundJobQueue _queue = new();
    private ServiceProvider? _services;
    private QuoteNotificationWorker? _worker;

    [Fact]
    public async Task A_single_queued_job_is_processed()
    {
        var sender = new FakeSender { SignalOnSentId = 1 };
        var worker = CreateWorker(sender);
        await worker.StartAsync(CancellationToken.None);

        Enqueue(1);

        await sender.Signalled.Task.WaitAsync(Wait.Limit);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
        Assert.Equal([1], sender.Sent);
    }

    [Fact]
    public async Task Jobs_are_processed_in_the_order_they_were_added()
    {
        var sender = new FakeSender { SignalOnSentId = 5 };
        var worker = CreateWorker(sender);
        Enqueue(1, 2, 3, 4, 5);

        await worker.StartAsync(CancellationToken.None);

        await sender.Signalled.Task.WaitAsync(Wait.Limit);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
        Assert.Equal([1, 2, 3, 4, 5], sender.Sent);
    }

    [Fact]
    public async Task A_failed_job_does_not_stop_the_next_jobs()
    {
        var sender = new FakeSender((quote, _) => quote.Id == 1
            ? throw new InvalidOperationException("Sending failed.")
            : Task.CompletedTask)
        {
            SignalOnSentId = 3
        };
        var worker = CreateWorker(sender);
        Enqueue(1, 2, 3);

        await worker.StartAsync(CancellationToken.None);

        await sender.Signalled.Task.WaitAsync(Wait.Limit);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Wait.Limit);
        Assert.Equal([1, 2, 3], sender.Started);
        Assert.Equal([2, 3], sender.Sent);
    }

    [Fact]
    public async Task Shutdown_finishes_the_jobs_that_are_still_queued()
    {
        // The first job is held open, so the others are certainly still queued when stop is called.
        var release = Wait.Signal();
        var sender = new FakeSender((_, token) => release.Task.WaitAsync(token));
        var worker = CreateWorker(sender);
        Enqueue(1, 2, 3, 4, 5);
        await worker.StartAsync(CancellationToken.None);
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);

        var stopping = worker.StopAsync(CancellationToken.None);

        Assert.False(stopping.IsCompleted);
        Assert.False(_queue.TryEnqueue(new QuoteCreatedJob(6)));
        release.SetResult();
        await stopping.WaitAsync(Wait.Limit);
        Assert.Equal([1, 2, 3, 4, 5], sender.Sent);
        Assert.Equal(0, _queue.Count);
    }

    [Fact]
    public async Task A_stuck_job_is_cancelled_when_the_shutdown_time_limit_expires()
    {
        // This job never finishes by itself; only cancellation can end it.
        var sender = new FakeSender((_, token) => Task.Delay(Timeout.Infinite, token));
        var worker = CreateWorker(sender);
        Enqueue(1, 2, 3);
        await worker.StartAsync(CancellationToken.None);
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);
        // Cancelled by hand, so the test decides when the time is up.
        using var timeLimit = new CancellationTokenSource();

        var stopping = worker.StopAsync(timeLimit.Token);
        Assert.False(stopping.IsCompleted);
        await timeLimit.CancelAsync();
        await stopping.WaitAsync(Wait.Limit);

        await worker.ExecuteTask!.WaitAsync(Wait.Limit);
        Assert.Equal([1], sender.Started);
        Assert.Empty(sender.Sent);
        Assert.Equal(2, _queue.Count);
    }

    public void Dispose()
    {
        _worker?.Dispose();
        _services?.Dispose();
    }

    private QuoteNotificationWorker CreateWorker(FakeSender sender)
    {
        _services = new ServiceCollection()
            .AddScoped<IQuoteRepository, FakeQuoteRepository>()
            .AddSingleton<IQuoteNotificationSender>(sender)
            .BuildServiceProvider(validateScopes: true);

        return _worker = new QuoteNotificationWorker(
            _queue,
            _services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<QuoteNotificationWorker>.Instance);
    }

    private void Enqueue(params int[] quoteIds)
    {
        foreach (var id in quoteIds)
            Assert.True(_queue.TryEnqueue(new QuoteCreatedJob(id)));
    }
}
