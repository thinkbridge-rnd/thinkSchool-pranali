using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IRefreshTokenRepository
{
    Task AddAsync(
        RefreshToken token, CancellationToken cancellationToken);

    Task<RefreshToken?> GetByHashAsync(
        string tokenHash, CancellationToken cancellationToken);

    // Revokes the old token and saves its replacement in one database save.
    Task RotateAsync(
        RefreshToken current, RefreshToken replacement,
        DateTimeOffset now, CancellationToken cancellationToken);

    Task RevokeAsync(
        RefreshToken token, DateTimeOffset now, CancellationToken cancellationToken);

    Task RevokeFamilyAsync(
        Guid familyId, DateTimeOffset now, CancellationToken cancellationToken);
}
