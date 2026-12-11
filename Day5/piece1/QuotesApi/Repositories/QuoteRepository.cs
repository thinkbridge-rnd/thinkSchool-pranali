using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Telemetry;

namespace QuotesApi.Repositories;

public class QuoteRepository(
    QuotesDbContext db,
    ILogger<QuoteRepository> logger,
    QuotesApiTelemetry telemetry) : IQuoteRepository
{
    public async Task<List<Quote>> GetQuotesAsync(
        int page, int size, CancellationToken cancellationToken)
    {
        // Custom span around the whole list operation: the delay and the EF Core query.
        using var activity = telemetry.ActivitySource.StartActivity("quotes.list");
        activity?.SetTag("page", page);
        activity?.SetTag("size", size);

        logger.LogInformation(
            "Fetching quotes for page {Page} with size {Size}",
            page, size);

        // DAY 5 DIAGNOSIS EXERCISE (TEMPORARY): intentional 1.5 s blocking delay so the slow
        // span shows up in Jaeger. Remove this line in the fix commit.
        Thread.Sleep(1500);

        return await db.Quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);
    }

    public async Task<Quote?> GetByIdAsync(
        int id, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Fetching quote with ID {QuoteId}", id);

        return await db.Quotes
            .FirstOrDefaultAsync(
                q => q.Id == id, cancellationToken);
    }

    public async Task<Quote> AddAsync(
        Quote quote, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Creating quote by author {Author}", quote.Author);

        db.Quotes.Add(quote);

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Quote created successfully with ID {QuoteId}", quote.Id);

        return quote;
    }

    public async Task<bool> DeleteAsync(
        int id, CancellationToken cancellationToken)
    {
        var quote = await GetByIdAsync(id, cancellationToken);

        if (quote is null)
        {
            logger.LogWarning(
                "Quote with ID {QuoteId} not found", id);

            return false;
        }

        db.Quotes.Remove(quote);

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Quote with ID {QuoteId} deleted successfully", id);

        return true;
    }
}