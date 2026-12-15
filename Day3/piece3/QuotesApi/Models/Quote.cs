namespace QuotesApi.Models;

// One validation failure, tied to the field that caused it.
public sealed record DomainError(string Field, string Message);

public sealed class QuoteCreateResult
{
    private QuoteCreateResult(Quote? quote, IReadOnlyList<DomainError> errors)
    {
        Quote = quote;
        Errors = errors;
    }

    public Quote? Quote { get; }

    public IReadOnlyList<DomainError> Errors { get; }

    public bool IsSuccess => Quote is not null;

    public static QuoteCreateResult Success(Quote quote) => new(quote, []);

    public static QuoteCreateResult Failure(IReadOnlyList<DomainError> errors) =>
        new(null, errors);
}

public class Quote
{
    public const int MinAuthorLength = 2;
    public const int MaxAuthorLength = 100;
    public const int MinTextLength = 3;
    public const int MaxTextLength = 1000;

    public int Id { get; set; }

    public string Author { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    // The creator's user ID taken from the token; null for quotes created before ownership was tracked.
    public string? CreatedByUserId { get; set; }

    // Trims author and text first, then checks the trimmed lengths, and stores only the trimmed values.
    public static QuoteCreateResult Create(string? author, string? text)
    {
        var errors = new List<DomainError>();

        var trimmedAuthor = (author ?? string.Empty).Trim();
        var trimmedText = (text ?? string.Empty).Trim();

        if (trimmedAuthor.Length < MinAuthorLength ||
            trimmedAuthor.Length > MaxAuthorLength)
        {
            errors.Add(new DomainError(
                "author",
                $"Author must contain {MinAuthorLength}–{MaxAuthorLength} characters."));
        }

        if (trimmedText.Length < MinTextLength ||
            trimmedText.Length > MaxTextLength)
        {
            errors.Add(new DomainError(
                "text",
                $"Quote text must contain {MinTextLength}–{MaxTextLength} characters."));
        }

        if (errors.Count > 0)
            return QuoteCreateResult.Failure(errors);

        return QuoteCreateResult.Success(new Quote
        {
            Author = trimmedAuthor,
            Text = trimmedText
        });
    }
}
