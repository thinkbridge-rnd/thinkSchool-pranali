namespace QuotesApi.Models;

public sealed record DomainError(string Field, string Message);

public sealed class QuoteCreateResult
{
    private QuoteCreateResult(Quote? quote, DomainError? error)
    {
        Quote = quote;
        Error = error;
    }

    public Quote? Quote { get; }

    public DomainError? Error { get; }

    public bool IsSuccess => Quote is not null;

    internal static QuoteCreateResult Success(Quote quote) => new(quote, null);

    internal static QuoteCreateResult Failure(string field, string message) =>
        new(null, new DomainError(field, message));
}

public class Quote
{
    public const int MaxAuthorLength = 200;
    public const int MaxTextLength = 1000;

    // Used by EF Core only; new quotes must come from Create.
    private Quote()
    {
    }

    public int Id { get; private set; }

    public string Author { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public bool IsDeleted { get; private set; }

    public void SoftDelete() => IsDeleted = true;

    public static QuoteCreateResult Create(string? author, string? text)
    {
        var trimmedAuthor = author?.Trim() ?? string.Empty;
        var trimmedText = text?.Trim() ?? string.Empty;

        if (trimmedAuthor.Length is < 1 or > MaxAuthorLength)
        {
            return QuoteCreateResult.Failure(
                "author", $"Author must contain 1-{MaxAuthorLength} characters.");
        }

        if (trimmedText.Length is < 1 or > MaxTextLength)
        {
            return QuoteCreateResult.Failure(
                "text", $"Quote text must contain 1-{MaxTextLength} characters.");
        }

        return QuoteCreateResult.Success(
            new Quote { Author = trimmedAuthor, Text = trimmedText });
    }
}