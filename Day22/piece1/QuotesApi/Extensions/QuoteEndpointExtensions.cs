using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuotesApi.Caching;
using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Extensions;

public static class QuoteEndpointExtensions
{
    public static WebApplication MapQuoteEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/quotes");

        // GET: /api/quotes?page=1&size=10
        group.MapGet("/", async (
            int page,
            int size,
            IQuoteRepository repository,
            CancellationToken cancellationToken) =>
        {
            if (page < 1 || size < 1 || size > 100)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["pagination"] =
                        ["Page must be positive and size must be between 1 and 100."]
                    });
            }

            var quotes = await repository.GetQuotesAsync(
                page, size, cancellationToken);

            return Results.Ok(quotes);
        });

        // POST: /api/quotes
        group.MapPost("/", async (
            CreateQuoteRequest request,
            ClaimsPrincipal user,
            IQuoteRepository repository,
            QuoteCache quoteCache,
            CancellationToken cancellationToken) =>
        {
            var errors = new Dictionary<string, string[]>();

            if (string.IsNullOrWhiteSpace(request.Author) ||
                request.Author.Length < 2 ||
                request.Author.Length > 100)
            {
                errors["author"] = ["Author must contain 2–100 characters."];
            }

            if (string.IsNullOrWhiteSpace(request.Text) ||
                request.Text.Length < 3 ||
                request.Text.Length > 1000)
            {
                errors["text"] = ["Quote text must contain 3–1000 characters."];
            }

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            // The owner comes from the verified token, never from the request body.
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            var quote = new Quote
            {
                Author = request.Author.Trim(),
                Text = request.Text.Trim(),
                CreatedByUserId = userId
            };

            // Also stores the QuoteCreated event in the outbox. The request does not publish it.
            var created = await repository.AddAsync(
                quote, cancellationToken);

            // Clears an earlier "not found" for this ID. The quote is saved, so a client
            // that disconnects now must not cancel this.
            await quoteCache.InvalidateAsync(created.Id, CancellationToken.None);

            return Results.Created(
                $"/api/quotes/{created.Id}", created);
        }).RequireAuthorization(Policies.CanEditQuotes);

        // GET: /api/quotes/{id}
        group.MapGet("/{id:int}", async (
            int id,
            QuoteCache quoteCache,
            CancellationToken cancellationToken) =>
        {
            var quote = await quoteCache.GetByIdAsync(
                id, cancellationToken);

            return quote is null
                ? Results.NotFound()
                : Results.Ok(quote);
        });

        // DELETE: /api/quotes/{id}
        group.MapDelete("/{id:int}", async (
            int id,
            ClaimsPrincipal user,
            IQuoteRepository repository,
            IAuthorizationService authorization,
            QuoteCache quoteCache,
            CancellationToken cancellationToken) =>
        {
            var quote = await repository.GetByIdAsync(
                id, cancellationToken);

            if (quote is null)
                return Results.NotFound();

            // Needs the quote itself, so it is checked here and not on the endpoint.
            var ownership = await authorization.AuthorizeAsync(
                user, quote, Policies.CanDeleteOwnQuote);

            if (!ownership.Succeeded)
                return Results.Forbid();

            var deleted = await repository.DeleteAsync(
                id, cancellationToken);

            if (!deleted)
                return Results.NotFound();

            // The quote is gone, so a client that disconnects now must not cancel this.
            await quoteCache.InvalidateAsync(id, CancellationToken.None);

            return Results.NoContent();
        }).RequireAuthorization(Policies.CanEditQuotes);

        return app;
    }
}