namespace QuotesApi.Models;

public class Quote
{
    public int Id { get; set; }

    public string Author { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    // The creator's user ID taken from the token; null for quotes created before ownership was tracked.
    public string? CreatedByUserId { get; set; }
}