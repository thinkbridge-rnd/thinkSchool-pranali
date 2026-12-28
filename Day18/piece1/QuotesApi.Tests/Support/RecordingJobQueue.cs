using System.Collections.Concurrent;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Tests.Support;

// The real queue, plus a record of every attempt to add a job and whether it was accepted.
// The endpoint adds the job before it responds, so the record is complete once the response arrives.
internal sealed class RecordingJobQueue : IBackgroundJobQueue
{
    private readonly BackgroundJobQueue _inner = new();
    private readonly ConcurrentQueue<(int QuoteId, bool Accepted)> _attempts = new();

    public (int QuoteId, bool Accepted)[] Attempts => [.. _attempts];

    public int Count => _inner.Count;

    public bool TryEnqueue(QuoteCreatedJob job)
    {
        var accepted = _inner.TryEnqueue(job);
        _attempts.Enqueue((job.QuoteId, accepted));
        return accepted;
    }

    public IAsyncEnumerable<QuoteCreatedJob> ReadAllAsync(CancellationToken cancellationToken) =>
        _inner.ReadAllAsync(cancellationToken);

    public void Complete() => _inner.Complete();
}
