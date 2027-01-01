namespace QuotesApi.Messaging;

// Publishes quote events. The outbox relay depends on this interface, so tests need no Azure.
public interface IQuoteEventPublisher
{
    // Throws when the event could not be published.
    Task PublishQuoteCreatedAsync(QuoteCreatedEvent quoteCreated, CancellationToken cancellationToken);
}
