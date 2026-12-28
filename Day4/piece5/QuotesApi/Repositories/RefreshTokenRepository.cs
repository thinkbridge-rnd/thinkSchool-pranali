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
        // Not tracked, so reading the same token again returns what is in the database now,
        // not the copy read earlier. Changes are made with ExecuteUpdateAsync, not by tracking.
        return await db.RefreshTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
    }

    public async Task<bool> RotateAsync(
        RefreshToken current, RefreshToken replacement,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);

        await LockFamilyAsync(current.FamilyId, cancellationToken);

        // Check and revoke in one statement, so only one request can win.
        var revokedRows = await db.RefreshTokens
            .Where(t => t.Id == current.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.ReplacedByToken, replacement.TokenHash),
                cancellationToken);

        // Disposing the transaction without committing rolls it back.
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
        await using var transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);

        await LockFamilyAsync(familyId, cancellationToken);

        await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    // Call only inside a transaction. Locks the family's first row until the transaction ends, so
    // rotation and revocation of one family never overlap. Without this, SQL Server could let a
    // revocation miss a replacement token that a rotation has not committed yet.
    // Only RotateAsync may add tokens to an existing family.
    private async Task LockFamilyAsync(Guid familyId, CancellationToken cancellationToken)
    {
        var firstId = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId)
            .MinAsync(t => t.Id, cancellationToken);

        // Changes no value, but the update takes an exclusive row lock.
        await db.RefreshTokens
            .Where(t => t.Id == firstId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAt, t => t.RevokedAt), cancellationToken);
    }
}
