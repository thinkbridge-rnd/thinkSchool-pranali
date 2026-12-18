namespace QuotesApi.Models;

// A single quote (author and text).
public class Quote
{
    public int Id { get; set; }

    public string Author { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}