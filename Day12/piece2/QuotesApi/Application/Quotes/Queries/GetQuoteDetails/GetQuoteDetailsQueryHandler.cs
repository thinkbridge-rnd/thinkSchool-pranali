using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetails;

public sealed class GetQuoteDetailsQueryHandler(
    QuotesDbContext db,
    ILogger<GetQuoteDetailsQueryHandler> logger)
    : IRequestHandler<GetQuoteDetailsQuery, QuoteDetailsReadModel?>
{
    public async Task<QuoteDetailsReadModel?> Handle(
        GetQuoteDetailsQuery query, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Fetching quote with ID {QuoteId}", query.Id);

        // Read-only: no change tracking, and only the columns the response needs.
        return await db.Quotes
            .AsNoTracking()
            .Where(q => q.Id == query.Id)
            .Select(q => new QuoteDetailsReadModel(
                q.Id,
                q.Author,
                q.Text,
                q.CreatedByUserId,
                q.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
