namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

// The data returned by GET /api/quotes/{id}. The property names and types match the
// Quote entity, so the JSON response is the same as before.
public sealed record QuoteDetailsReadModel(
    int Id,
    string Author,
    string Text,
    string? CreatedByUserId,
    DateTimeOffset CreatedAt);
