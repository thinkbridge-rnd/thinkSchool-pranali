using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.DTOs;

namespace QuotesApi.Extensions;

// Day 11 - Piece 2: the same endpoint and response as Piece 1, optimised.
//   Piece 1 (N+1): 1 query for the authors, then 1 more query for EACH author (51 round trips).
//   Piece 2: ONE SQL statement. It uses OUTER APPLY with SELECT TOP (3) for each author, so SQL Server
//   can run one index seek per author on IX_Quotes_Author_CreatedAt_Id instead of ranking every row
//   (the LEFT JOIN + ROW_NUMBER() form that EF Core produced from LINQ scanned the table once per author).
// The route, the validation (1-100) and the response contract are unchanged.
// Program.cs maps it only in the Development and Profiling environments, never in Production.
public static class ProfilingEndpointExtensions
{
    public const int MinAuthorCount = 1;
    public const int MaxAuthorCount = 100;
    public const int QuotesPerAuthor = 3;

    // One flat row per (author, quote). OUTER APPLY keeps an author even if it has no quote, so
    // Id, Text and CreatedAt are nullable. They are null only in that case, which the grouping handles.
    public sealed record AuthorQuoteRow(string Author, int? Id, string? Text, DateTimeOffset? CreatedAt);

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

            // Both values are interpolated, so EF Core sends them as SQL parameters (@p0, @p1), never as text.
            // Authors: the first authorCount distinct names, in order. Each author: its latest QuotesPerAuthor
            // quotes via OUTER APPLY, so the lookup is correlated to a.Author and can seek on the index.
            FormattableString sql = $"""
                SELECT a.[Author] AS [Author], q.[Id] AS [Id], q.[Text] AS [Text], q.[CreatedAt] AS [CreatedAt]
                FROM (SELECT DISTINCT TOP ({authorCount}) [Author] FROM [Quotes] ORDER BY [Author]) AS a
                OUTER APPLY (
                    SELECT TOP ({QuotesPerAuthor}) [Id], [Text], [CreatedAt]
                    FROM [Quotes]
                    WHERE [Author] = a.[Author]
                    ORDER BY [CreatedAt] DESC, [Id] DESC
                ) AS q
                ORDER BY a.[Author], q.[CreatedAt] DESC, q.[Id] DESC
                """;

            var rows = await db.Database
                .SqlQuery<AuthorQuoteRow>(sql)
                .ToListAsync(cancellationToken);

            // Group the flat rows into the response shape. The SQL sorts rows by author, so every
            // author's rows are next to each other, and a new author starts when the name changes.
            var result = new List<AuthorLatestQuotes>(authorCount);
            string? currentAuthor = null;
            List<AuthorQuote> currentQuotes = [];

            foreach (var row in rows)
            {
                if (row.Author != currentAuthor)
                {
                    currentAuthor = row.Author;
                    currentQuotes = [];
                    result.Add(new AuthorLatestQuotes(row.Author, currentQuotes));
                }

                // Skip the all-NULL row that OUTER APPLY returns for an author with no quotes.
                if (row.Id is int id && row.Text is not null && row.CreatedAt is DateTimeOffset createdAt)
                {
                    currentQuotes.Add(new AuthorQuote(id, row.Text, createdAt));
                }
            }

            return Results.Ok(new SlowAuthorsResponse(authorCount, result));
        });

        return app;
    }
}
