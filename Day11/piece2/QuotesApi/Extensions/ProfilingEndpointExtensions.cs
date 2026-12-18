using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.DTOs;

namespace QuotesApi.Extensions;

// Day 11 - Piece 2: the same endpoint and response as Piece 1, optimised.
//   Piece 1 (N+1): 1 query for the authors, then 1 more query for EACH author (51 round trips).
//   Piece 2: one LINQ projection. EF Core sends ONE SQL statement that returns the authors and
//   each author's latest quotes, using a correlated TOP (3) per author. The index
//   IX_Quotes_Author_CreatedAt_Id (created by the SQL Server migration) lets each part seek.
// The route, the validation (1-100) and the response contract are unchanged.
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

            // One server-side projection: the first N distinct authors (fixed order), and for each one
            // its latest QuotesPerAuthor quotes, newest first. No loop, no second round trip.
            var result = await db.Quotes
                .Select(q => q.Author)
                .Distinct()
                .OrderBy(author => author)
                .Take(authorCount)
                .Select(author => new AuthorLatestQuotes(
                    author,
                    db.Quotes
                        .Where(q => q.Author == author)
                        .OrderByDescending(q => q.CreatedAt)
                        .ThenByDescending(q => q.Id)
                        .Take(QuotesPerAuthor)
                        .Select(q => new AuthorQuote(q.Id, q.Text, q.CreatedAt))
                        .ToList()))
                .ToListAsync(cancellationToken);

            return Results.Ok(new SlowAuthorsResponse(authorCount, result));
        });

        return app;
    }
}
