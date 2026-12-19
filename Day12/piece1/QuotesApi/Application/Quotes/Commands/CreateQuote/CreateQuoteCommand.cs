using MediatR;
using QuotesApi.Models;

namespace QuotesApi.Application.Quotes.Commands.CreateQuote;

// The data needed to create a quote. OwnerUserId is taken from the verified token,
// never from the request body. It is nullable so the handler can run validation
// before it checks the owner, which keeps the original order of checks.
public sealed record CreateQuoteCommand(string Author, string Text, string? OwnerUserId)
    : IRequest<CreateQuoteResult>;

// The outcome of the command. Exactly one of these is set:
// Errors (400), Unauthorized (401), or Quote (201).
public sealed record CreateQuoteResult
{
    public Quote? Quote { get; init; }

    public IDictionary<string, string[]>? Errors { get; init; }

    public bool Unauthorized { get; init; }
}
