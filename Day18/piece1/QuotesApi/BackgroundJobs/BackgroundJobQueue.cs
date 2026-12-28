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
