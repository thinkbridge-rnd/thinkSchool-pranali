using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace QuotesApi.Tests.Support;

// Gives one app its own loggers and records one category. A Serilog sink is not reliable here:
// the app's Serilog setup shares one global logger, which tests running in parallel overwrite.
internal sealed class RecordingLoggerFactory(string category, ILogger recorder) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) =>
        categoryName == category ? recorder : NullLogger.Instance;

    public void AddProvider(ILoggerProvider provider) { }

    public void Dispose() { }
}
