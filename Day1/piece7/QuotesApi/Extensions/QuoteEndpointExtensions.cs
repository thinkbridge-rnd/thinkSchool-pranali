using Microsoft.AspNetCore.Mvc;
using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Extensions;

// HTTP endpoints for quotes (list, get, create, delete).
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
            IQuoteRepository repository,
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

            var quote = new Quote
            {
                Author = request.Author.Trim(),
                Text = request.Text.Trim()
            };

            var created = await repository.AddAsync(
                quote, cancellationToken);

            return Results.Created(
                $"/api/quotes/{created.Id}", created);
        });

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
            IQuoteRepository repository,
            CancellationToken cancellationToken) =>
        {
            var deleted = await repository.DeleteAsync(
                id, cancellationToken);

            return deleted
                ? Results.NoContent()
                : Results.NotFound();
        });

        return app;
    }
}