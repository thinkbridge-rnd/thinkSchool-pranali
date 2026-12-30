using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Services;
using QuotesApi.Telemetry;

namespace QuotesApi.Repositories;

public class QuoteRepository(
    QuotesDbContext db,
    IClock clock,
    ILogger<QuoteRepository> logger,
    QuotesApiTelemetry telemetry) : IQuoteRepository
{
    public async Task<List<Quote>> GetQuotesAsync(
        int page, int size, CancellationToken cancellationToken)
    {
        // Custom span around the whole list operation, including the EF Core query.
        using var activity = telemetry.ActivitySource.StartActivity("quotes.list");
        activity?.SetTag("page", page);
        activity?.SetTag("size", size);

        logger.LogInformation(
            "Fetching quotes for page {Page} with size {Size}",
            page, size);

        return await db.Quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);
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

    // Saves the quote and its QuoteCreated event in one transaction: both are committed or neither.
    // Nothing is sent to Service Bus here.
    public async Task<Quote> AddAsync(
        Quote quote, CancellationToken cancellationToken)
    {
        // The event must say who created the quote, or no consumer could accept it.
        ArgumentException.ThrowIfNullOrWhiteSpace(quote.CreatedByUserId);

        logger.LogInformation(
            "Creating quote by author {Author}", quote.Author);

        // Disposing a transaction that was not committed rolls it back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Saved first, because the database assigns the ID that the event carries.
        db.Quotes.Add(quote);
        await db.SaveChangesAsync(cancellationToken);

        var now = clock.UtcNow;
        var quoteCreated = new QuoteCreatedEvent(Guid.NewGuid(), quote.Id, quote.CreatedByUserId, now);

        db.OutboxMessages.Add(new OutboxMessage
        {
            EventId = quoteCreated.EventId,
            Type = nameof(QuoteCreatedEvent),
            Payload = JsonSerializer.Serialize(quoteCreated, JsonSerializerOptions.Web),
            QuoteId = quote.Id,
            CreatedAtUtc = now.UtcDateTime,
            NextAttemptAtUtc = now.UtcDateTime
        });
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Quote created successfully with ID {QuoteId}, event {EventId}",
            quote.Id, quoteCreated.EventId);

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