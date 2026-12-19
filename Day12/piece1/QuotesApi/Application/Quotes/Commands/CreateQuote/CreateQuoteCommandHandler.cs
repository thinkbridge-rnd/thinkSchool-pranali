using MediatR;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Application.Quotes.Commands.CreateQuote;

public sealed class CreateQuoteCommandHandler(IQuoteRepository repository, IClock clock)
    : IRequestHandler<CreateQuoteCommand, CreateQuoteResult>
{
    public async Task<CreateQuoteResult> Handle(
        CreateQuoteCommand command, CancellationToken cancellationToken)
    {
        // 1. Validation. Same rules, messages and order as the original endpoint.
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.Author) ||
            command.Author.Length < 2 ||
            command.Author.Length > 100)
        {
            errors["author"] = ["Author must contain 2–100 characters."];
        }

        if (string.IsNullOrWhiteSpace(command.Text) ||
            command.Text.Length < 3 ||
            command.Text.Length > 1000)
        {
            errors["text"] = ["Quote text must contain 3–1000 characters."];
        }

        if (errors.Count > 0)
            return new CreateQuoteResult { Errors = errors };

        // 2. Owner check. Runs after validation, as before.
        if (string.IsNullOrEmpty(command.OwnerUserId))
            return new CreateQuoteResult { Unauthorized = true };

        // 3. Build the quote with the same trimming and server-side timestamp, then save it.
        var quote = new Quote
        {
            Author = command.Author.Trim(),
            Text = command.Text.Trim(),
            CreatedByUserId = command.OwnerUserId,
            // The creation time comes from the server clock (UTC), never from the request body.
            CreatedAt = clock.UtcNow
        };

        var created = await repository.AddAsync(quote, cancellationToken);

        return new CreateQuoteResult { Quote = created };
    }
}
