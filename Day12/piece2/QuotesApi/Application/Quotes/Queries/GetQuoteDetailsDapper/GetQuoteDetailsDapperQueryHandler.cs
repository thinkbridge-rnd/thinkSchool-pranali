using Dapper;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QuotesApi.Application.Quotes.Queries.GetQuoteDetails;
using QuotesApi.Data;

namespace QuotesApi.Application.Quotes.Queries.GetQuoteDetailsDapper;

public sealed class GetQuoteDetailsDapperQueryHandler(
    QuotesDbContext db,
    ILogger<GetQuoteDetailsDapperQueryHandler> logger)
    : IRequestHandler<GetQuoteDetailsDapperQuery, QuoteDetailsReadModel?>
{
    private const string Sql = """
        SELECT Id, Author, Text, CreatedByUserId, CreatedAt
        FROM Quotes
        WHERE Id = @Id
        """;

    public async Task<QuoteDetailsReadModel?> Handle(
        GetQuoteDetailsDapperQuery query, CancellationToken cancellationToken)
    {
        logger.LogInformation("Fetching quote with ID {QuoteId}", query.Id);

        // The connection belongs to the DbContext. Do not dispose it. Dapper opens it only
        // if it is closed, and closes only what it opened.
        var connection = db.Database.GetDbConnection();

        var command = new CommandDefinition(
            Sql,
            new { Id = query.Id },
            cancellationToken: cancellationToken);

        // Returns null when no row matches, the same as FirstOrDefaultAsync.
        return await connection.QueryFirstOrDefaultAsync<QuoteDetailsReadModel>(command);
    }
}
