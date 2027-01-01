using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

// Consumes one subscription of the topic. A subclass says which one and which handler to call.
//
// Service Bus locks each message for one receiver at a time. Receivers of one subscription must
// share a database, so that the handlers' deduplication covers them all. The app as a whole is
// meant to run as a single instance, because of the outbox relay.
//
// A message is completed only after its handler succeeds. Otherwise it is abandoned, which makes
// it available again at once. After the subscription's maximum delivery count, Service Bus moves
// it to the dead-letter queue.
public abstract class SubscriptionWorker(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    IServiceScopeFactory scopeFactory,
    string subscriptionName,
    ILogger logger) : BackgroundService
{
    // Tells the instances apart in the logs.
    private readonly int _instanceId = Environment.ProcessId;

    // Cancelled only when the host's shutdown time limit expires, so that a message already being
    // handled gets the chance to finish.
    private readonly CancellationTokenSource _shutdownDeadline = new();

    // Calls the subscription's handler, resolved from the message's own scope.
    protected abstract Task HandleAsync(
        IServiceProvider services,
        string messageId,
        QuoteCreatedEvent quoteCreated,
        CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Disposing the processor closes its connection links.
        await using var processor = client.CreateProcessor(
            options.Value.TopicName,
            subscriptionName,
            new ServiceBusProcessorOptions
            {
                ReceiveMode = ServiceBusReceiveMode.PeekLock,
                AutoCompleteMessages = false,
                // One message at a time, which also keeps the logs easy to follow.
                MaxConcurrentCalls = 1
            });
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += LogProcessorErrorAsync;

        await processor.StartProcessingAsync(stoppingToken);
        logger.LogInformation(
            "Instance {InstanceId} is listening on subscription {Subscription}",
            _instanceId, subscriptionName);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown has started.
        }

        // Takes no new messages, and returns once the one being handled is finished.
        await processor.StopProcessingAsync(CancellationToken.None);
        logger.LogInformation(
            "Instance {InstanceId} stopped listening on subscription {Subscription}",
            _instanceId, subscriptionName);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(_shutdownDeadline.Cancel);
        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _shutdownDeadline.Dispose();
        base.Dispose();
    }

    private async Task ProcessAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;

        try
        {
            var quoteCreated = QuoteCreatedEventReader.Read(message.MessageId, message.Body);

            await using var scope = scopeFactory.CreateAsyncScope();
            await HandleAsync(
                scope.ServiceProvider, message.MessageId, quoteCreated, _shutdownDeadline.Token);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Instance {InstanceId} failed on {Subscription}: MessageId {MessageId}, delivery {DeliveryCount}",
                _instanceId, subscriptionName, message.MessageId, message.DeliveryCount);
            await AbandonAsync(args);
            return;
        }

        try
        {
            // No token: the work is done, so shutdown must not stop us from saying so.
            await args.CompleteMessageAsync(message, CancellationToken.None);
            logger.LogInformation(
                "Instance {InstanceId} completed on {Subscription}: MessageId {MessageId}, delivery {DeliveryCount}",
                _instanceId, subscriptionName, message.MessageId, message.DeliveryCount);
        }
        catch (Exception exception)
        {
            // For example, the lock expired. The message comes back and is skipped as a duplicate.
            logger.LogError(
                exception,
                "Could not complete MessageId {MessageId} on {Subscription}; it will be delivered again",
                message.MessageId, subscriptionName);
        }
    }

    private async Task AbandonAsync(ProcessMessageEventArgs args)
    {
        try
        {
            await args.AbandonMessageAsync(args.Message, cancellationToken: CancellationToken.None);
        }
        catch (Exception exception)
        {
            // The lock then expires by itself, and the message is delivered again.
            logger.LogError(
                exception,
                "Could not abandon MessageId {MessageId} on {Subscription}",
                args.Message.MessageId, subscriptionName);
        }
    }

    // Problems receiving, such as a failed sign-in or a lost connection. The processor retries.
    private Task LogProcessorErrorAsync(ProcessErrorEventArgs args)
    {
        logger.LogError(
            args.Exception,
            "Service Bus error on {Subscription} while doing {ErrorSource}",
            subscriptionName, args.ErrorSource);
        return Task.CompletedTask;
    }
}
