using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.DTOs;

namespace QuotesApi.Extensions;

// Day 11 - Task 1: an endpoint that is slow ON PURPOSE, so it can be profiled.
//   Problem 1 (N+1): 1 query for the authors, then 1 more query for EACH author.
//   Problem 2 (missing index): Quotes.Author has no index, so every query reads the whole table.
// This is a teaching example. Do not copy this pattern into real endpoints.
// Program.cs maps it only in the Development and Profiling environments, never in Production.
public static class ProfilingEndpointExtensions
{
    public const int MinAuthorCount = 1;
    public const int MaxAuthorCount = 100;
    public const int QuotesPerAuthor = 3;

    public static WebApplication MapProfilingEndpoints(this WebApplication app)
    {
        // GET: /api/authors/slow?authorCount=50
        app.MapGet("/api/authors/slow", async (
            int authorCount,
            QuotesDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (authorCount < MinAuthorCount || authorCount > MaxAuthorCount)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["authorCount"] =
                        [$"authorCount must be between {MinAuthorCount} and {MaxAuthorCount}."]
                    });
            }

            // Query 1 (runs once): the first N distinct authors, in a fixed order.
            var authors = await db.Quotes
                .Select(q => q.Author)
                .Distinct()
                .OrderBy(author => author)
                .Take(authorCount)
                .ToListAsync(cancellationToken);

            // Queries 2 ... N+1 (run once PER AUTHOR): this loop is the N+1 problem, kept on purpose.
            // The queries run one after another: a DbContext cannot run two queries at the same time.
            // Both queries are projections, so EF Core tracks no entities.
            var result = new List<AuthorLatestQuotes>(authors.Count);
            foreach (var author in authors)
            {
                var latestQuotes = await db.Quotes
                    .Where(q => q.Author == author)
                    .OrderByDescending(q => q.CreatedAt)
                    .ThenByDescending(q => q.Id)
                    .Take(QuotesPerAuthor)
                    .Select(q => new AuthorQuote(q.Id, q.Text, q.CreatedAt))
                    .ToListAsync(cancellationToken);

                result.Add(new AuthorLatestQuotes(author, latestQuotes));
            }

            return Results.Ok(new SlowAuthorsResponse(authorCount, result));
        });

        return app;
    }
}
