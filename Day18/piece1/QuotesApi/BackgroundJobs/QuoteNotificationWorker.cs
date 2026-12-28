using QuotesApi.Repositories;

namespace QuotesApi.BackgroundJobs;

// Runs the queued jobs one at a time, off the HTTP request threads.
//
// Shutdown finishes the jobs that are already queued, within the host's time limit:
//   1. StopAsync completes the queue, so no new job is accepted.
//   2. The read loop keeps going and ends by itself once the queue is empty.
//   3. If the time limit expires first, the job token is cancelled and the loop stops.
//
// The loop deliberately does not listen to ExecuteAsync's stoppingToken. That token is cancelled
// as soon as shutdown starts, so listening to it would abandon the queued jobs.
public sealed class QuoteNotificationWorker(
    IBackgroundJobQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<QuoteNotificationWorker> logger) : BackgroundService
{
    // How long a cancelled job gets to stop before shutdown carries on without it.
    private static readonly TimeSpan CancellationGracePeriod = TimeSpan.FromSeconds(2);

    // Cancelled only when the shutdown time limit expires.
    private readonly CancellationTokenSource _jobCancellation = new();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => ProcessQueueAsync();

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Close the queue first, so that it can only get shorter from here.
        queue.Complete();
        logger.LogInformation("Worker stopping with {Count} job(s) still queued", queue.Count);

        // cancellationToken is the host's "time is up" signal. Pass it on to the running job.
        using var registration = cancellationToken.Register(_jobCancellation.Cancel);

        // Cancels stoppingToken, then waits until the loop ends or the time limit expires.
        await base.StopAsync(cancellationToken);

        // .NET 10 starts ExecuteAsync on the thread pool. A stop that arrives before it has
        // started cancels it, so the queued jobs are run here instead.
        if (ExecuteTask is { IsCanceled: true })
        {
            await ProcessQueueAsync();
        }
        else if (ExecuteTask is { IsCompleted: false } running)
        {
            // Time is up and the loop has not finished: give it a moment to react to cancellation.
            await _jobCancellation.CancelAsync();
            try
            {
                await running.WaitAsync(CancellationGracePeriod, CancellationToken.None);
            }
            catch (TimeoutException)
            {
                logger.LogError("A job ignored cancellation and was still running at shutdown");
            }
        }

        if (queue.Count > 0)
        {
            logger.LogWarning(
                "Shutdown time limit reached: {Count} queued job(s) were not processed",
                queue.Count);
        }
        else
        {
            logger.LogInformation("Worker stopped with no jobs left in the queue");
        }
    }

    public override void Dispose()
    {
        // Ends the loop if the host is disposed without being stopped.
        _jobCancellation.Cancel();
        _jobCancellation.Dispose();
        base.Dispose();
    }

    private async Task ProcessQueueAsync()
    {
        var jobToken = _jobCancellation.Token;

        try
        {
            await foreach (var job in queue.ReadAllAsync(jobToken))
            {
                await ProcessJobAsync(job, jobToken);

                // The reader notices cancellation only when it has to wait, so check here too.
                // Otherwise it would go on taking the jobs that are still queued.
                if (jobToken.IsCancellationRequested)
                    break;
            }
        }
        catch (OperationCanceledException) when (jobToken.IsCancellationRequested)
        {
            // Cancelled while waiting for a job. This is a normal part of shutdown.
        }
    }

    // Never throws: one failed job must not stop the worker, and an exception that escapes
    // ExecuteAsync would stop the whole application.
    private async Task ProcessJobAsync(QuoteCreatedJob job, CancellationToken cancellationToken)
    {
        try
        {
            logger.LogInformation("Processing job for quote {QuoteId}", job.QuoteId);

            // The worker is a singleton, but the repository and its DbContext are scoped,
            // so each job gets its own scope.
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IQuoteRepository>();
            var sender = scope.ServiceProvider.GetRequiredService<IQuoteNotificationSender>();

            var quote = await repository.GetByIdAsync(job.QuoteId, cancellationToken);
            if (quote is null)
            {
                logger.LogWarning(
                    "Quote {QuoteId} no longer exists; no notification sent", job.QuoteId);
                return;
            }

            await sender.SendQuoteCreatedAsync(quote, cancellationToken);

            logger.LogInformation("Finished job for quote {QuoteId}", job.QuoteId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Job for quote {QuoteId} was cancelled because shutdown time ran out", job.QuoteId);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Job for quote {QuoteId} failed", job.QuoteId);
        }
    }
}
