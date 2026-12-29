using QuotesApi.Models;

namespace QuotesApi.BackgroundJobs;

// Simulates sending a notification: it waits a moment, as a call to an email service would,
// and then writes a log line. Nothing leaves the application.
public sealed class LoggingQuoteNotificationSender(
    ILogger<LoggingQuoteNotificationSender> logger) : IQuoteNotificationSender
{
    private static readonly TimeSpan SimulatedDelay = TimeSpan.FromMilliseconds(500);

    public async Task SendQuoteCreatedAsync(Quote quote, CancellationToken cancellationToken)
    {
        await Task.Delay(SimulatedDelay, cancellationToken);

        logger.LogInformation("Notification sent for quote {QuoteId}", quote.Id);
    }
}
