using QuotesApi.Services;

namespace Quotes.Tests.Unit.Support;

// A clock the test controls, so time-based results are the same on every run.
public sealed class FakeClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}
