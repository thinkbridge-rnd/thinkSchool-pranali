# Day 18, Piece 1: Background Jobs

## 1. Objective and overview

**Objective:** move slow work off the HTTP request thread.

This is a copy of the Day 17 Quotes API (.NET 10) with one background job added: after a quote
is created, a notification is "sent". Sending is simulated with a 500 ms asynchronous delay and
a log line. No external service is called.

```
POST /api/quotes -> save quote -> TryEnqueue(quote ID) -> 201 Created
                                        |
                            bounded Channel<T> (100)
                                        |
          QuoteNotificationWorker: new DI scope -> load quote -> send notification
```

| File                                                         | Responsibility             |
| ------------------------------------------------------------ | -------------------------- |
| `QuotesApi/BackgroundJobs/QuoteCreatedJob.cs`                | The job: only the quote ID |
| `QuotesApi/BackgroundJobs/IBackgroundJobQueue.cs`            | Queue contract             |
| `QuotesApi/BackgroundJobs/BackgroundJobQueue.cs`             | Bounded `Channel<T>` queue |
| `QuotesApi/BackgroundJobs/IQuoteNotificationSender.cs`       | Sending contract           |
| `QuotesApi/BackgroundJobs/LoggingQuoteNotificationSender.cs` | Simulated sender           |
| `QuotesApi/BackgroundJobs/QuoteNotificationWorker.cs`        | The `BackgroundService`    |
| `QuotesApi.Tests/`                                           | 35 xUnit tests             |

Registration, in `Extensions/InfrastructureExtensions.cs`:

```csharp
// One queue shared by the requests and the worker that drains it in the background.
services.AddSingleton<IBackgroundJobQueue, BackgroundJobQueue>();
services.AddSingleton<IQuoteNotificationSender, LoggingQuoteNotificationSender>();
services.AddHostedService<QuoteNotificationWorker>();
```

No NuGet package was added to the API, and there is no database migration.

## 2. The BackgroundService

```csharp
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
```

Design points:

- **Scopes:** the worker is a singleton, but the repository and its `DbContext` are scoped, so
  each job creates its own scope with `IServiceScopeFactory`.
- **Errors:** each job has its own `try/catch`. A failure is logged and the next job runs. This
  matters because an exception that escapes `ExecuteAsync` stops the host by default.
- **Deleted quotes:** if the quote no longer exists, the worker logs a warning and skips it.

## 3. The queue: a bounded Channel\<T\>

```csharp
namespace QuotesApi.BackgroundJobs;

// Work to do after a quote has been created.
// It carries only the quote's ID, never a DbContext, HttpContext or other request-scoped object:
// the job runs after the request has ended, so the worker loads the quote again in its own scope.
public sealed record QuoteCreatedJob(int QuoteId);
```

```csharp
namespace QuotesApi.BackgroundJobs;

// An in-memory queue between the HTTP requests (which add jobs) and the background worker
// (which runs them). Jobs still waiting when the process is killed or crashes are lost.
public interface IBackgroundJobQueue
{
    // The number of jobs waiting to be read.
    int Count { get; }

    // Adds a job without waiting. Returns false when the job was NOT accepted, because the queue
    // is full or has been completed. The caller must handle false, for example by logging it.
    bool TryEnqueue(QuoteCreatedJob job);

    // Returns jobs in the order they were added, waiting asynchronously while the queue is empty.
    // The sequence ends once Complete() has been called and every waiting job has been read.
    // Cancelling the token stops the reading with an OperationCanceledException.
    IAsyncEnumerable<QuoteCreatedJob> ReadAllAsync(CancellationToken cancellationToken);

    // Stops accepting new jobs. Jobs already waiting can still be read. Safe to call twice.
    void Complete();
}
```

```csharp
using System.Threading.Channels;

namespace QuotesApi.BackgroundJobs;

// IBackgroundJobQueue on a bounded Channel<T>. The channel is thread-safe, so many requests can
// add jobs while the worker reads them. Register it as a singleton, so both use the same channel.
public sealed class BackgroundJobQueue : IBackgroundJobQueue
{
    // The most jobs that can wait. The limit stops a burst of requests from using unlimited memory.
    public const int Capacity = 100;

    private readonly Channel<QuoteCreatedJob> _channel =
        Channel.CreateBounded<QuoteCreatedJob>(new BoundedChannelOptions(Capacity)
        {
            // With Wait, TryWrite returns false when the channel is full. It does not block.
            // The Drop modes must not be used: they return true and silently discard a job.
            FullMode = BoundedChannelFullMode.Wait
        });

    public int Count => _channel.Reader.Count;

    public bool TryEnqueue(QuoteCreatedJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return _channel.Writer.TryWrite(job);
    }

    public IAsyncEnumerable<QuoteCreatedJob> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    // TryComplete, unlike Complete, does not throw when the channel is already completed.
    public void Complete() => _channel.Writer.TryComplete();
}
```

Why this design:

- `Channel<T>` is thread-safe and lets the reader wait without blocking a thread.
  `ConcurrentQueue<T>` would need a separate signal or polling.
- The limit of 100 stops a burst of requests from using unlimited memory.
- `Complete()` gives shutdown a clean way to say "no new jobs, finish what you have".

## 4. How POST /api/quotes enqueues without waiting

From `Extensions/QuoteEndpointExtensions.cs`:

```csharp
var created = await repository.AddAsync(
    quote, cancellationToken);

// The quote is saved. The notification is left to the background worker: TryEnqueue
// returns at once, and the job does not use this request's cancellation token.
if (!jobQueue.TryEnqueue(new QuoteCreatedJob(created.Id)))
{
    loggerFactory.CreateLogger(typeof(QuoteEndpointExtensions).FullName!).LogWarning(
        "Notification for quote {QuoteId} was not queued: the queue is full or shutting down",
        created.Id);
}

return Results.Created(
    $"/api/quotes/{created.Id}", created);
```

- The quote is saved **first**. If saving fails, nothing is queued.
- `TryEnqueue` calls `ChannelWriter.TryWrite`, which returns immediately. The request never
  waits for the notification.
- With `FullMode = Wait`, `TryWrite` returns `false` when the queue is full. It does not block,
  and no job is discarded silently.
- If the job is refused (queue full or closed), a warning is logged and the response is still
  `201 Created`, because the quote was saved.
- The job does not receive the request's `CancellationToken`, which belongs to the request.

## 5. Graceful shutdown

Two different signals matter:

| Signal                                              | Meaning                  | Effect in this worker                     |
| --------------------------------------------------- | ------------------------ | ----------------------------------------- |
| `stoppingToken` (given to `ExecuteAsync`)           | Shutdown has **started** | Deliberately ignored by the read loop     |
| Job token (`_jobCancellation`, owned by the worker) | Shutdown time is **up**  | Cancels the current job and ends the loop |

The job token is linked to the token the host passes to `StopAsync`, which is cancelled when the
shutdown time limit expires (30 seconds by default, shared by the whole host).

Sequence:

1. Ctrl+C or `SIGTERM` makes the host call `StopAsync`.
2. `queue.Complete()` closes the queue, so no new job is accepted.
3. The `StopAsync` token is registered to cancel the job token.
4. `base.StopAsync` cancels `stoppingToken` and waits for the loop or the time limit.
5. The loop keeps draining. If the queue empties in time, `ReadAllAsync` ends and the loop exits.
6. If time runs out, the job token is cancelled, the loop stops, and the number of jobs left in
   the queue is logged.
7. A job that ignores cancellation gets 2 more seconds, then shutdown continues without it.

Two details:

- If the loop read with `stoppingToken`, it would quit at step 4 and abandon the queued jobs.
- A channel reader notices cancellation only when it has to wait. The loop therefore also checks
  the job token after each job.

## 6. Ctrl+C verification (running API)

Quotes were created through `POST /api/quotes`, then Ctrl+C was pressed while jobs were still
queued. Excerpt from the console (namespaces and most lines removed):

```
10:06:12 INF  QuoteNotificationWorker: Worker stopping with 34 job(s) still queued
10:06:13 INF  LoggingQuoteNotificationSender: Notification sent for quote 66
10:06:13 INF  QuoteNotificationWorker: Finished job for quote 66
10:06:13 INF  QuoteNotificationWorker: Processing job for quote 67
   ... quotes 67 to 99 processed in order ...
10:06:30 INF  LoggingQuoteNotificationSender: Notification sent for quote 100
10:06:30 INF  QuoteNotificationWorker: Finished job for quote 100
10:06:30 INF  QuoteNotificationWorker: Worker stopped with no jobs left in the queue
```

| Observation                        | Value                 |
| ---------------------------------- | --------------------- |
| Jobs waiting when shutdown started | 34 (quotes 67 to 100) |
| Jobs already being processed       | 1 (quote 66)          |
| Jobs completed after Ctrl+C        | All 35                |
| Time taken                         | About 18 seconds      |
| Jobs lost                          | None                  |

The process stayed alive until the queue was drained, and finished within the 30-second limit.

## 7. IHostedService and BackgroundService

|                   | `IHostedService`                                     | `BackgroundService`                                      |
| ----------------- | ---------------------------------------------------- | -------------------------------------------------------- |
| What it is        | Interface: `StartAsync`, `StopAsync`                 | Abstract class that implements `IHostedService`          |
| What you write    | Both start and stop logic                            | `ExecuteAsync`; override `StopAsync` only if needed      |
| Long-running work | You start, track and cancel the task yourself        | The task and `stoppingToken` are handled for you         |
| Startup           | The host awaits `StartAsync`                         | In .NET 10, all of `ExecuteAsync` runs in the background |
| Typical use       | Short start or stop actions, such as warming a cache | Continuous loops, such as draining a queue               |

Both are registered with `AddHostedService`.

## 8. When to choose Hangfire

**Choose Hangfire over a hosted service when scheduled or queued work must survive restarts and
needs retries, cron schedules, a dashboard or coordination across several app instances.**

A hosted service with `PeriodicTimer` is enough for simple repeating work that may be skipped or
repeated after a restart. Hangfire is not used in this exercise.

## 9. Automated tests

Run from `Day18/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

Result: **35 passed, 0 failed, 0 skipped** (same result in repeated runs).

| Area                                                       | Tests |
| ---------------------------------------------------------- | ----- |
| Background worker, queue and non-blocking `POST` (below)   | 7     |
| Quote API: status codes, permissions, validation, contents | 20    |
| API and background job together, and worker recovery       | 8     |

### Background worker, queue and non-blocking POST (7)

| Test                                                            | Result |
| --------------------------------------------------------------- | ------ |
| `A_single_queued_job_is_processed`                              | Passed |
| `Jobs_are_processed_in_the_order_they_were_added`               | Passed |
| `A_failed_job_does_not_stop_the_next_jobs`                      | Passed |
| `Shutdown_finishes_the_jobs_that_are_still_queued`              | Passed |
| `A_stuck_job_is_cancelled_when_the_shutdown_time_limit_expires` | Passed |
| `A_full_queue_refuses_more_jobs`                                | Passed |
| `Post_returns_201_without_waiting_for_the_notification`         | Passed |

### API regression tests (20)

In `Api/QuotesEndpointTests.cs`:

| Test                                                  | Result |
| ----------------------------------------------------- | ------ |
| `GetQuotes_ValidPage_Returns200`                      | Passed |
| `GetQuotes_PageZero_Returns400ProblemDetails`         | Passed |
| `GetQuoteById_MissingQuote_Returns404`                | Passed |
| `PostQuote_NoToken_Returns401`                        | Passed |
| `PostQuote_TokenWithoutWriteScope_Returns403`         | Passed |
| `PostQuote_AuthorTooShort_Returns400ProblemDetails`   | Passed |
| `DeleteQuote_NotOwner_Returns403`                     | Passed |
| `DeleteQuote_Owner_Returns204`                        | Passed |

In `Api/QuotesCharacterizationTests.cs`:

| Test                                                          | Result |
| ------------------------------------------------------------- | ------ |
| `GetQuoteById_ExistingQuote_Returns200WithStoredFields`       | Passed |
| `PostQuote_ValidRequest_Returns201WithLocationAndBody`        | Passed |
| `PostQuote_SurroundingSpaces_IsStoredTrimmed`                 | Passed |
| `PostQuote_AtLengthBoundaries_Returns201` (lengths 2 and 3)   | Passed |
| `PostQuote_AtLengthBoundaries_Returns201` (lengths 100, 1000) | Passed |
| `PostQuote_TextTooShort_Returns400WithTextError`              | Passed |
| `PostQuote_TextTooLong_Returns400WithTextError`               | Passed |
| `PostQuote_AuthorTooLong_Returns400WithAuthorError`           | Passed |
| `PostQuote_WhitespaceOnlyAuthor_Returns400WithAuthorError`    | Passed |
| `PostQuote_EmptyBody_Returns400WithBothErrors`                | Passed |
| `PostQuote_InvalidBodyWithoutUserId_Returns400`               | Passed |
| `PostQuote_ValidBodyWithoutUserId_Returns401`                 | Passed |

### API and background job integration and recovery (8)

In `Api/QuoteNotificationApiTests.cs`:

| Test                                                          | Result |
| ------------------------------------------------------------- | ------ |
| `PostQuote_InvalidBody_Returns400AndQueuesNothing`            | Passed |
| `PostQuote_NoToken_Returns401AndQueuesNothing`                | Passed |
| `PostQuote_TokenWithoutWriteScope_Returns403AndQueuesNothing` | Passed |
| `PostQuote_ValidRequest_SendsNotificationForTheStoredQuote`   | Passed |
| `PostQuote_QueueFull_Returns201AndKeepsTheQuote`              | Passed |
| `DeleteQuote_BeforeItsJobRuns_SkipsItsNotification`           | Passed |

In `QuoteNotificationWorkerRecoveryTests.cs`:

| Test                                                             | Result |
| ---------------------------------------------------------------- | ------ |
| `A_job_for_a_missing_quote_is_skipped_and_the_next_jobs_still_run` | Passed |
| `A_cancellation_that_is_not_shutdown_counts_as_a_failed_job`     | Passed |

### How the tests work

- Timing is controlled with `TaskCompletionSource`, and the shutdown time limit is cancelled by
  hand. The 10-second waits only stop a broken test from hanging.
- The API tests use test settings and a new temporary SQLite file each.
- **Check that the shutdown test can fail:** in a throwaway copy, jobs were made to cancel as
  soon as `stoppingToken` fired. `Shutdown_finishes_the_jobs_that_are_still_queued` failed and
  the other six tests that existed at that time passed.

### Where the API regression tests come from

The 20 API regression tests were adapted from the integration tests in Day 12 Piece 2.

- **Database:** Day 12 runs them against SQL Server in a Testcontainers container. Here, each
  test host gets its own temporary SQLite file, which is deleted afterwards. No Docker is needed,
  but these tests do not show how the API behaves on SQL Server.
- **`CreatedAt`:** the Day 18 `Quote` has no such field, so those checks were left out.
- **One merged test:** `PostQuote_ValidRequest_Returns201AndSetsOwner` checked the same behaviour
  as `PostQuote_ValidRequest_Returns201WithLocationAndBody`, so only the latter was kept.

### Shared Serilog logger in tests

- Several `WebApplicationFactory` hosts can run in the same test process, because test classes
  run in parallel.
- The application's `AddSerilog` call does not set `preserveStaticLogger: true`, so the hosts
  share Serilog's global logger. (The comment in `Program.cs` says each host gets its own.)
- A log entry from one app can therefore reach another app's logger. A first version of the
  queue-full warning check, which listened through Serilog, failed in some full runs for this
  reason.
- `Support/RecordingLoggerFactory.cs` gives the host in the queue-full test its own logger
  factory, so its warning is captured reliably.
- No production logging configuration was changed.

### Continuous integration

`.github/workflows/ci.yml` has a job for this test project. On GitHub Actions (Linux), it ran
on commit `6e282c8` with **35 passed, 0 failed, 0 skipped**. The other results above are from a
local Windows machine.

### Behaviour without a saved test

Other behaviour was checked once, without a saved test:

| Behaviour                                                        | How it was checked                         |
| ---------------------------------------------------------------- | ------------------------------------------ |
| A job that ignores cancellation cannot block shutdown            | Temporary harness                          |
| Stopping right after startup loses no job                        | Temporary harness, 500 attempts            |

## 10. Known limitations

- **The queue is in memory.** A crash, forced kill or power loss loses all waiting jobs, as well
  as the one in progress.
- **Refused jobs are not retried.** The quote exists, but only the log records that no
  notification was queued.
- **Failed jobs are not retried.**
- **A full queue cannot drain in time.** 100 jobs at 500 ms each need about 50 seconds, more than
  the 30-second limit. This is calculated, not tested.
- **The 2-second grace period can run past the host's limit,** and a platform may kill the
  process first.
- **One worker and no per-job timeout,** so a slow job delays all the jobs behind it.
- **A small gap remains:** if the process stops, or the save is cancelled, just after the
  database commits, a quote is saved with no job.
- **Each app instance has its own queue.** Jobs are not shared between replicas.

If notifications must not be lost, use durable storage, such as an outbox table, a message
broker or Hangfire.

## Running it

Set the user secrets once (this project has its own `UserSecretsId`), then start the API:

```powershell
cd QuotesApi
dotnet user-secrets set "Jwt:SigningKey" "<random text, at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "<a password>"
dotnet run --launch-profile http
```
