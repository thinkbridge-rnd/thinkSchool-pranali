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

    public async Task<bool> RotateAsync(
        RefreshToken current, RefreshToken replacement,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);

        // Revokes the token only if no other request has revoked it first.
        var revokedRows = await db.RefreshTokens
            .Where(t => t.Id == current.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.ReplacedByToken, replacement.TokenHash),
                cancellationToken);

        // Another request already rotated or revoked it; disposing the
        // transaction without committing rolls it back.
        if (revokedRows == 0)
            return false;

        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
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
