using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

public sealed class AuditSubscriptionWorker(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<AuditSubscriptionWorker> logger)
    : SubscriptionWorker(client, options, scopeFactory, AuditHandler.SubscriptionName, logger)
{
    protected override Task HandleAsync(
        IServiceProvider services,
        string messageId,
        QuoteCreatedEvent quoteCreated,
        CancellationToken cancellationToken) =>
        services.GetRequiredService<AuditHandler>()
            .HandleAsync(messageId, quoteCreated, cancellationToken);
}
