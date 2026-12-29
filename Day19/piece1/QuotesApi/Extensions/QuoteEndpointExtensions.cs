using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using QuotesApi.DTOs;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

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
            IQuoteEventPublisher publisher,
            IOptions<ServiceBusOptions> serviceBusOptions,
            IClock clock,
            ILoggerFactory loggerFactory,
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

            var created = await repository.AddAsync(
                quote, cancellationToken);

            // The quote is saved, so from here on nothing may fail the request. The publish has its
            // own time limit and does not use the request's token: a client that disconnects now
            // must not cancel the event for a quote that already exists.
            try
            {
                using var timeout = new CancellationTokenSource(serviceBusOptions.Value.PublishTimeout);

                // WaitAsync enforces the limit even if the publisher is slow to notice the token.
                await publisher
                    .PublishQuoteCreatedAsync(
                        new QuoteCreatedEvent(created.Id, userId, clock.UtcNow), timeout.Token)
                    .WaitAsync(timeout.Token);
            }
            catch (Exception exception)
            {
                // There is no outbox, so the event is not retried later.
                loggerFactory.CreateLogger(typeof(QuoteEndpointExtensions).FullName!).LogError(
                    exception,
                    "QuoteCreated for quote {QuoteId} was not confirmed as published; the quote is saved",
                    created.Id);
            }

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