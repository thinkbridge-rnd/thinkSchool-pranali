using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace QuotesApi.Telemetry;

// Owns the ActivitySource and Meter for the app's own telemetry.
public sealed class QuotesApiTelemetry : IDisposable
{
    public const string SourceName = "QuotesApi";

    public ActivitySource ActivitySource { get; } = new(SourceName);

    private readonly Meter _meter = new(SourceName);

    public Counter<long> CacheHits { get; }

    public Counter<long> CacheMisses { get; }

    public QuotesApiTelemetry()
    {
        CacheHits = _meter.CreateCounter<long>("quotes.cache.hits");
        CacheMisses = _meter.CreateCounter<long>("quotes.cache.misses");
    }

    public void Dispose()
    {
        ActivitySource.Dispose();
        _meter.Dispose();
    }
}