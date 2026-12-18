using QuotesApi.Models;

namespace QuotesApi.Repositories;

// Saves and loads quotes.
public interface IQuoteRepository
{
    Task<List<Quote>> GetQuotesAsync(
        int page, int size, CancellationToken cancellationToken);

    Task<int> CountAsync(CancellationToken cancellationToken);

    Task<Quote?> GetByIdAsync(
        int id, CancellationToken cancellationToken);

    Task<Quote> AddAsync(
        Quote quote, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(
        int id, CancellationToken cancellationToken);
}
