namespace QuotesApi.Models;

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

    internal static QuoteCreateResult Success(Quote quote) => new(quote, []);

    internal static QuoteCreateResult Failure(IReadOnlyList<DomainError> errors) =>
        new(null, errors);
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

    // The creator's user ID taken from the token; null for quotes created before ownership was tracked.
    public string? CreatedByUserId { get; private set; }

    public void SoftDelete() => IsDeleted = true;

    public static QuoteCreateResult Create(
        string? author, string? text, string? createdByUserId = null)
    {
        var trimmedAuthor = author?.Trim() ?? string.Empty;
        var trimmedText = text?.Trim() ?? string.Empty;

        var errors = new List<DomainError>();

        if (trimmedAuthor.Length is < 1 or > MaxAuthorLength)
        {
            errors.Add(new DomainError(
                "author", $"Author must contain 1-{MaxAuthorLength} characters."));
        }

        if (trimmedText.Length is < 1 or > MaxTextLength)
        {
            errors.Add(new DomainError(
                "text", $"Quote text must contain 1-{MaxTextLength} characters."));
        }

        if (errors.Count > 0)
            return QuoteCreateResult.Failure(errors);

        return QuoteCreateResult.Success(new Quote
        {
            Author = trimmedAuthor,
            Text = trimmedText,
            CreatedByUserId = createdByUserId
        });
    }
}
