using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

// EF Core version of the quote repository.
public class QuoteRepository(
    QuotesDbContext db,
    ILogger<QuoteRepository> logger) : IQuoteRepository
{
    public async Task<List<Quote>> GetQuotesAsync(
        int page, int size, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Fetching quotes for page {Page} with size {Size}",
            page, size);

        return await db.Quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        return await db.Quotes.CountAsync(cancellationToken);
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