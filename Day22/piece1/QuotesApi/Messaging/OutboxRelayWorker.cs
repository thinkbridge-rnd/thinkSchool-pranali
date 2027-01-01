namespace QuotesApi.Messaging;

// Runs the outbox relay in the background, every two seconds, for as long as the app runs. The
// relay uses a DbContext, which is scoped, so each pass resolves it from a scope of its own.
public sealed class OutboxRelayWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxRelayWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("The outbox relay is running");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<OutboxRelay>()
                    .RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // For example, the database is unavailable. An exception leaving this method
                // would stop the whole app, and the next pass may well succeed.
                logger.LogError(exception, "An outbox relay pass failed; it will be tried again");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation("The outbox relay has stopped");
    }
}
