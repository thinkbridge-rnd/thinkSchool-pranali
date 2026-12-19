using MediatR;
using QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetailsDapper;

// Same input and output as GetQuoteDetailsQuery, served by Dapper instead of EF Core.
public sealed record GetQuoteDetailsDapperQuery(int Id) : IRequest<QuoteDetailsReadModel?>;
