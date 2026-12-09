using QuotesApi.Services;

namespace Quotes.Tests.Integration.Support;

// A clock the test controls, so time-based results are the same on every run.
public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}
