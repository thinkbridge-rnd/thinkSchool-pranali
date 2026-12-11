using System.Collections;
using System.Diagnostics;

namespace Quotes.Tests.Integration.Support;

// Receives the finished spans from OpenTelemetry's in-memory exporter.
// Each QuotesApiFactory owns its own collector, so there is no shared or static exporter state.
// Spans finish on request threads, so every access is guarded by a lock.
public sealed class SpanCollector : ICollection<Activity>
{
    private readonly List<Activity> _spans = [];
    private readonly object _gate = new();

    public int Count { get { lock (_gate) return _spans.Count; } }
    public bool IsReadOnly => false;

    public void Add(Activity item) { lock (_gate) _spans.Add(item); }
    public void Clear() { lock (_gate) _spans.Clear(); }
    public bool Contains(Activity item) { lock (_gate) return _spans.Contains(item); }
    public bool Remove(Activity item) { lock (_gate) return _spans.Remove(item); }
    public void CopyTo(Activity[] array, int arrayIndex) { lock (_gate) _spans.CopyTo(array, arrayIndex); }

    // A copy, so a test can read it while new spans keep arriving.
    public IReadOnlyList<Activity> Snapshot() { lock (_gate) return _spans.ToList(); }

    public IEnumerator<Activity> GetEnumerator() => Snapshot().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // All spans of one trace. OpenTelemetry listens process-wide, so a test always filters
    // by the trace id it started itself.
    public IReadOnlyList<Activity> ForTrace(ActivityTraceId traceId) =>
        Snapshot().Where(s => s.TraceId == traceId).ToList();

    // The ASP.NET Core server span can finish a moment after the client already has the
    // response, so wait until the trace contains it (or time out).
    public async Task<IReadOnlyList<Activity>> WaitForTraceAsync(ActivityTraceId traceId, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (true)
        {
            var spans = ForTrace(traceId);
            if (spans.Any(s => s.Kind == ActivityKind.Server) || DateTime.UtcNow >= deadline)
                return spans;
            await Task.Delay(25);
        }
    }
}
