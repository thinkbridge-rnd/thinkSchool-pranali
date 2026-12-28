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
