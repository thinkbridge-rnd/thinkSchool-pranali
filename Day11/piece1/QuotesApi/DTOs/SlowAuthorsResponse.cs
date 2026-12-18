namespace QuotesApi.DTOs;

/// <summary>Response of the Day 11 profiling endpoint GET /api/authors/slow.</summary>
public sealed record SlowAuthorsResponse(
    int RequestedAuthors,
    IReadOnlyList<AuthorLatestQuotes> Authors);

/// <summary>One author and that author's latest quotes, newest first.</summary>
public sealed record AuthorLatestQuotes(
    string Author,
    IReadOnlyList<AuthorQuote> LatestQuotes);

/// <summary>A quote as returned by the profiling endpoint.</summary>
public sealed record AuthorQuote(int Id, string Text, DateTimeOffset CreatedAt);
