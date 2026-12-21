using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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

            var totalCount = await repository.CountAsync(cancellationToken);

            return Results.Ok(new PagedResponse<Quote>(
                quotes, page, size, totalCount));
        });

        // POST: /api/quotes
        group.MapPost("/", async (
            CreateQuoteRequest request,
            ClaimsPrincipal user,
            IQuoteRepository repository,
            CancellationToken cancellationToken) =>
        {
            // The owner comes from the verified token, never from the request body.
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            var result = Quote.Create(request.Author, request.Text, userId);

            if (!result.IsSuccess)
            {
                return Results.ValidationProblem(
                    result.Errors.ToDictionary(
                        e => e.Field, e => new[] { e.Message }));
            }

            var created = await repository.AddAsync(
                result.Quote!, cancellationToken);

            return Results.Created(
                $"/api/quotes/{created.Id}", created);
        }).RequireAuthorization(Policies.CanEditQuotes);

        // GET: /api/quotes/{id}
        group.MapGet("/{id:int}", async (
            int id,
            IQuoteRepository repository,
            CancellationToken cancellationToken) =>
        {
            var quote = await repository.GetByIdAsync(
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

            return deleted
                ? Results.NoContent()
                : Results.NotFound();
        }).RequireAuthorization(Policies.CanEditQuotes);

        return app;
    }
}
