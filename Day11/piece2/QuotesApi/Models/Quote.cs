namespace QuotesApi.Models;

public class Quote
{
    public int Id { get; set; }

    public string Author { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    // The creator's user ID taken from the token; null for quotes created before ownership was tracked.
    public string? CreatedByUserId { get; set; }

    // When the quote was created, in UTC (set from IClock by the POST endpoint).
    // Quotes that existed before this column was added get the migration default 2026-12-14 00:00:00 +00:00.
    public DateTimeOffset CreatedAt { get; set; }
}