using System.Diagnostics;

namespace Quotes.Tests.Integration.Support;

// A W3C trace context that a test sends as the "traceparent" header, as an upstream caller would.
// The API joins this trace, so the test knows the trace id to filter on and the parent span id
// the server span must point to.
public sealed class TestTrace
{
    public ActivityTraceId TraceId { get; } = ActivityTraceId.CreateRandom();
    public ActivitySpanId ParentSpanId { get; } = ActivitySpanId.CreateRandom();

    // Format: version-traceid-parentid-flags. "01" = sampled.
    public string TraceParent => $"00-{TraceId.ToHexString()}-{ParentSpanId.ToHexString()}-01";

    public HttpRequestMessage Request(HttpMethod method, string url, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Add("traceparent", TraceParent);
        return request;
    }
}
