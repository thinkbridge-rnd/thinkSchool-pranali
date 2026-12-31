using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace QuotesApi.Tests.Support;

// Keeps what was logged, for behaviour that shows only in the log. It keeps the named values
// (such as QuoteId) and not the message text, so rewording a message does not break a test.
internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<(LogLevel Level, object? QuoteId, Exception? Exception)> _entries = new();

    public (LogLevel Level, object? QuoteId, Exception? Exception)[] Entries => [.. _entries];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
        var quoteId = values.FirstOrDefault(value => value.Key == "QuoteId").Value;
        _entries.Enqueue((logLevel, quoteId, exception));
    }
}
