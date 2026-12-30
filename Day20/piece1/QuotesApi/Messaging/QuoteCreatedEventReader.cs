using System.Text.Json;

namespace QuotesApi.Messaging;

// The message is not a usable QuoteCreatedEvent. Delivering it again cannot fix it.
public sealed class InvalidQuoteCreatedEventException(string message, Exception? innerException = null)
    : Exception(message, innerException);

// Turns a received message into a QuoteCreatedEvent, or throws. No handler sees a message that
// has not passed these checks.
public static class QuoteCreatedEventReader
{
    public static QuoteCreatedEvent Read(string? messageId, BinaryData body)
    {
        // Deduplication depends on it.
        if (string.IsNullOrWhiteSpace(messageId))
            throw new InvalidQuoteCreatedEventException("The message has no MessageId.");

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(body.ToMemory().Span, JsonSerializerOptions.Web);
        }
        catch (JsonException exception)
        {
            throw new InvalidQuoteCreatedEventException("The body is not a valid event in JSON.", exception);
        }

        // The properties are nullable so that a missing one is noticed. Reading "{}" straight
        // into QuoteCreatedEvent would give quote 0, which looks like a deleted quote.
        if (payload is null)
            throw new InvalidQuoteCreatedEventException("The body is JSON null.");

        if (payload.QuoteId is not > 0)
            throw new InvalidQuoteCreatedEventException("quoteId is missing or not positive.");

        // 128 is the size of the column it is stored in.
        if (string.IsNullOrWhiteSpace(payload.CreatedByUserId) || payload.CreatedByUserId.Length > 128)
            throw new InvalidQuoteCreatedEventException("createdByUserId is missing, blank or too long.");

        if (payload.OccurredAt is not { } occurredAt || occurredAt == default)
            throw new InvalidQuoteCreatedEventException("occurredAt is missing or not set.");

        if (payload.EventId is not { } eventId || eventId == Guid.Empty)
            throw new InvalidQuoteCreatedEventException("eventId is missing or empty.");

        return new QuoteCreatedEvent(eventId, payload.QuoteId.Value, payload.CreatedByUserId, occurredAt);
    }

    private sealed record Payload(
        Guid? EventId, int? QuoteId, string? CreatedByUserId, DateTimeOffset? OccurredAt);
}
