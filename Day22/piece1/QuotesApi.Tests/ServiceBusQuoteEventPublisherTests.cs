using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuotesApi.Extensions;
using QuotesApi.Messaging;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

// What the real publisher hands to the Azure SDK. Nothing leaves the process.
public sealed class ServiceBusQuoteEventPublisherTests
{
    [Fact]
    public async Task Sends_the_event_as_JSON_to_the_topic_with_a_stable_MessageId()
    {
        var client = new RecordingClient();
        var publisher = new ServiceBusQuoteEventPublisher(
            client,
            Options.Create(new ServiceBusOptions { TopicName = "quote-events-day20" }),
            NullLogger<ServiceBusQuoteEventPublisher>.Instance);
        var quoteCreated = new QuoteCreatedEvent(
            Guid.NewGuid(), 101, "7", new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero));

        await publisher.PublishQuoteCreatedAsync(quoteCreated, CancellationToken.None);
        await publisher.PublishQuoteCreatedAsync(quoteCreated, CancellationToken.None);

        Assert.Equal("quote-events-day20", client.TopicName);
        Assert.Equal(2, client.Sender.Messages.Count);
        Assert.All(client.Sender.Messages,
            m => Assert.Equal(quoteCreated.EventId.ToString(), m.MessageId));
        var message = client.Sender.Messages[0];
        Assert.Equal("application/json", message.ContentType);
        using var body = JsonDocument.Parse(message.Body.ToString());
        Assert.Equal(quoteCreated.EventId, body.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal(101, body.RootElement.GetProperty("quoteId").GetInt32());
        Assert.Equal("7", body.RootElement.GetProperty("createdByUserId").GetString());
        Assert.Equal(quoteCreated.OccurredAt, body.RootElement.GetProperty("occurredAt").GetDateTimeOffset());
    }

    // The API tests replace the publisher, so this checks the real registration. Creating the
    // client and sender opens no connection and asks for no sign-in.
    [Fact]
    public async Task The_app_registrations_can_build_the_real_publisher()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceBus:FullyQualifiedNamespace"] = "example.servicebus.windows.net",
                ["ServiceBus:TopicName"] = "quote-events-day20"
            })
            .Build();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration)
            .BuildServiceProvider();

        var publisher = services.GetRequiredService<IQuoteEventPublisher>();

        Assert.IsType<ServiceBusQuoteEventPublisher>(publisher);
    }

    // Day 19 shares the namespace, so the topic is what keeps the two apart.
    [Fact]
    public async Task The_app_is_configured_for_the_Day_20_topic()
    {
        await using var factory = new QuotesApiFactory();

        var options = factory.Services.GetRequiredService<IOptions<ServiceBusOptions>>().Value;

        Assert.Equal("quote-events-day20", options.TopicName);
    }

    // The SDK's clients have virtual methods and protected constructors so that tests can do this.
    private sealed class RecordingClient : ServiceBusClient
    {
        public RecordingSender Sender { get; } = new();

        public string? TopicName { get; private set; }

        public override ServiceBusSender CreateSender(string queueOrTopicName)
        {
            TopicName = queueOrTopicName;
            return Sender;
        }
    }

    private sealed class RecordingSender : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];

        public override Task SendMessageAsync(
            ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }
}
