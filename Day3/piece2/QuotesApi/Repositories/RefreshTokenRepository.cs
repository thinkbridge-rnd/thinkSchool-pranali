using Microsoft.EntityFrameworkCore;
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

    public async Task<RefreshToken?> GetByHashAsync(
        string tokenHash, CancellationToken cancellationToken)
    {
        return await db.RefreshTokens
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
    }

    public async Task RotateAsync(
        RefreshToken current, RefreshToken replacement,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        current.RevokedAt = now;
        current.ReplacedByToken = replacement.TokenHash;
        db.RefreshTokens.Add(replacement);

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokeAsync(
        RefreshToken token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        token.RevokedAt = now;

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokeFamilyAsync(
        Guid familyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
    }
}
