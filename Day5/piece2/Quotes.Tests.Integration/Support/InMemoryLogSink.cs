using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace Quotes.Tests.Integration.Support;

// Keeps every Serilog event in memory so tests can inspect them.
// One instance per QuotesApiFactory (no static state), and thread-safe because
// requests may log from several threads at once.
public sealed class InMemoryLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    // Events written by our own code (SourceContext "QuotesApi....") while handling a request
    // to the given path. RequestPath comes from ASP.NET Core's own request log scope,
    // so this grouping does not depend on the TraceId middleware being tested.
    public IReadOnlyList<LogEvent> ApplicationEventsFor(string requestPath) =>
        _events.ToArray()
            .Where(e => StringProperty(e, "SourceContext")?.StartsWith("QuotesApi.", StringComparison.Ordinal) == true)
            .Where(e => StringProperty(e, "RequestPath") == requestPath)
            .ToList();

    // Events from one log category (SourceContext), for code that logs outside an HTTP request.
    public IReadOnlyList<LogEvent> EventsFrom(string sourceContext) =>
        _events.ToArray()
            .Where(e => StringProperty(e, "SourceContext") == sourceContext)
            .ToList();

    public static string? StringProperty(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue { Value: string text }
            ? text
            : null;
}
