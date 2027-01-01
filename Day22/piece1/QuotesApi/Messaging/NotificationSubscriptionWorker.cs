using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

public sealed class NotificationSubscriptionWorker(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<NotificationSubscriptionWorker> logger)
    : SubscriptionWorker(client, options, scopeFactory, NotificationHandler.SubscriptionName, logger)
{
    protected override Task HandleAsync(
        IServiceProvider services,
        string messageId,
        QuoteCreatedEvent quoteCreated,
        CancellationToken cancellationToken) =>
        services.GetRequiredService<NotificationHandler>()
            .HandleAsync(messageId, quoteCreated, cancellationToken);
}
