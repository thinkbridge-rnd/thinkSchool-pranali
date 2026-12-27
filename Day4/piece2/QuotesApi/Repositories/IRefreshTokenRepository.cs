using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IRefreshTokenRepository
{
    Task AddAsync(
        RefreshToken token, CancellationToken cancellationToken);

    Task<RefreshToken?> GetByHashAsync(
        string tokenHash, CancellationToken cancellationToken);

    // Revokes the old token and saves its replacement in one transaction.
    // Returns false, and saves nothing, if the old token was already revoked.
    Task<bool> RotateAsync(
        RefreshToken current, RefreshToken replacement,
        DateTimeOffset now, CancellationToken cancellationToken);

    Task RevokeFamilyAsync(
        Guid familyId, DateTimeOffset now, CancellationToken cancellationToken);
}
