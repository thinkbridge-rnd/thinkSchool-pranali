using MediatR;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

// Asks for one quote by its ID. Returns null when no quote has that ID.
public sealed record GetQuoteDetailsQuery(int Id) : IRequest<QuoteDetailsReadModel?>;
