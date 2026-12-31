using System.Diagnostics;

namespace QuotesApi.Telemetry;

// Owns the ActivitySource for the app's own spans. Registered as a singleton, so it is
// created once per host and disposed with it. Program.cs collects it with AddSource(SourceName).
public sealed class QuotesApiTelemetry : IDisposable
{
    public const string SourceName = "QuotesApi";

    public ActivitySource ActivitySource { get; } = new(SourceName);

    public void Dispose() => ActivitySource.Dispose();
}
