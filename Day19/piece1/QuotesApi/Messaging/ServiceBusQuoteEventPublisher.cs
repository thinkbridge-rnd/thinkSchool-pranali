using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace QuotesApi.Messaging;

// Sends quote events to the Service Bus topic. The topic gives each subscription its own copy.
//
// Register as a singleton: the sender is thread-safe and reuses one connection. The DI container
// disposes the ServiceBusClient at shutdown, which also closes the senders it created.
public sealed class ServiceBusQuoteEventPublisher(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options,
    ILogger<ServiceBusQuoteEventPublisher> logger) : IQuoteEventPublisher
{
    private readonly ServiceBusSender _sender = client.CreateSender(options.Value.TopicName);

    public async Task PublishQuoteCreatedAsync(
        QuoteCreatedEvent quoteCreated, CancellationToken cancellationToken)
    {
        var message = new ServiceBusMessage(
            BinaryData.FromObjectAsJson(quoteCreated, JsonSerializerOptions.Web))
        {
            MessageId = QuoteCreatedEvent.MessageIdFor(quoteCreated.QuoteId),
            ContentType = "application/json",
            Subject = nameof(QuoteCreatedEvent)
        };

        await _sender.SendMessageAsync(message, cancellationToken);

        logger.LogInformation(
            "Published QuoteCreated for quote {QuoteId} with MessageId {MessageId}",
            quoteCreated.QuoteId, message.MessageId);
    }
}
