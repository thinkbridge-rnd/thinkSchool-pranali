using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public class RefreshTokenRepository(QuotesDbContext db) : IRefreshTokenRepository
{
    public async Task AddAsync(
        RefreshToken token, CancellationToken cancellationToken)
    {
        db.RefreshTokens.Add(token);

        await db.SaveChangesAsync(cancellationToken);
    }
}
