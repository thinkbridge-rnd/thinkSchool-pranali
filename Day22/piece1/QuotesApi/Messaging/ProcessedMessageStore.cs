using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

// The duplicate check and the save that both handlers share.
internal static class ProcessedMessageStore
{
    public static Task<bool> WasProcessedAsync(
        this QuotesDbContext db,
        string subscriptionName,
        string messageId,
        CancellationToken cancellationToken) =>
        db.ProcessedMessages.AnyAsync(
            p => p.SubscriptionName == subscriptionName && p.MessageId == messageId,
            cancellationToken);

    // Saves the processed-message record together with everything else the context is tracking.
    // SaveChanges is one transaction, so either all of it is committed or none of it.
    //
    // Returns false when the message turns out to be processed already: another consumer recorded
    // it between the caller's check and this save, and the database key refused the second record.
    public static async Task<bool> TrySaveAsProcessedAsync(
        this QuotesDbContext db,
        ProcessedMessage processed,
        CancellationToken cancellationToken)
    {
        db.ProcessedMessages.Add(processed);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();

            // Asking the database works for every provider, without reading error codes.
            // If the record is not there, the failure was something else and must not be hidden.
            if (!await db.WasProcessedAsync(
                    processed.SubscriptionName, processed.MessageId, cancellationToken))
                throw;

            return false;
        }
    }
}
