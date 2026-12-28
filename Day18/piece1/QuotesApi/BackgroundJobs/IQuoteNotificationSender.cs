using QuotesApi.Models;

namespace QuotesApi.BackgroundJobs;

// Sends the notification for a new quote. The worker depends on this interface, so a real
// sender (email, push) or a test fake can replace the logging one.
public interface IQuoteNotificationSender
{
    // Implementations must pass the token to their slow calls, so that shutdown can cancel them.
    Task SendQuoteCreatedAsync(Quote quote, CancellationToken cancellationToken);
}
