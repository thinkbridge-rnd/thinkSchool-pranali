using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IRefreshTokenRepository
{
    Task AddAsync(
        RefreshToken token, CancellationToken cancellationToken);
}
