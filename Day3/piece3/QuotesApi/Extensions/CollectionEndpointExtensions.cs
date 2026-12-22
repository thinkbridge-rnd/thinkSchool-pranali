using System.Security.Claims;
using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapGet("/{id:int}", GetAsync)
            .WithName("GetCollection")
            .WithSummary("Get a collection with its items")
            .Produces<CollectionResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
        group.MapPost("/", CreateAsync)
            .WithName("CreateCollection")
            .WithSummary("Create a collection")
            .Produces<CollectionResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .RequireAuthorization(Policies.CanEditQuotes);
        group.MapPost("/{id:int}/items", AddItemAsync)
            .WithName("AddCollectionItem")
            .WithSummary("Add an existing quote to a collection")
            .Produces<CollectionResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireAuthorization(Policies.CanEditQuotes);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync)
            .WithName("RemoveCollectionItem")
            .WithSummary("Remove a quote from a collection without deleting the quote")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireAuthorization(Policies.CanEditQuotes);

        return app;
    }

    private static async Task<IResult> GetAsync(
        int id,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var collection = await service.GetAsync(id, cancellationToken);
        return collection is not null
            ? Results.Ok(ToResponse(collection))
            : Results.NotFound();
    }

    // The owner is always the caller from the verified token, never a value from the request body.
    private static int? CurrentUserId(ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    // Returns null when the caller owns the collection; otherwise the response to send.
    private static async Task<IResult?> RequireOwnerAsync(
        int collectionId,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var userId = CurrentUserId(user);
        if (userId is null)
            return Results.Unauthorized();

        var collection = await service.GetAsync(collectionId, cancellationToken);
        if (collection is null)
            return Results.NotFound();

        return collection.OwnerId == userId.Value ? null : Results.Forbid();
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var userId = CurrentUserId(user);
        if (userId is null)
            return Results.Unauthorized();

        var result = await service.CreateAsync(request.Name, userId.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Created($"/api/collections/{result.Collection.Id}", ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        if (request.QuoteId is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["quoteId"] = ["Quote ID is required."]
            });
        }

        var forbidden = await RequireOwnerAsync(id, user, service, cancellationToken);
        if (forbidden is not null)
            return forbidden;

        var result = await service.AddItemAsync(id, request.QuoteId.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Ok(ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

    private static async Task<IResult> RemoveItemAsync(
        int id,
        int quoteId,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var forbidden = await RequireOwnerAsync(id, user, service, cancellationToken);
        if (forbidden is not null)
            return forbidden;

        var result = await service.RemoveItemAsync(id, quoteId, cancellationToken);
        return result.Collection is not null
            ? Results.NoContent()
            : ToErrorResponse(result);
    }

    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items.Select(item =>
                new CollectionItemResponse(item.QuoteId, item.AddedAt)).ToArray());

    private static IResult ToErrorResponse(CollectionResult result)
    {
        if (result.Error is CollectionError.InvalidName or CollectionError.InvalidOwnerId
            or CollectionError.InvalidQuoteId)
        {
            var field = result.Error switch
            {
                CollectionError.InvalidName => "name",
                CollectionError.InvalidOwnerId => "ownerId",
                _ => "quoteId"
            };
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [field] = [result.Message!]
            });
        }

        var status = result.Error switch
        {
            CollectionError.CollectionNotFound or CollectionError.QuoteNotFound or
                CollectionError.ItemNotFound => StatusCodes.Status404NotFound,
            CollectionError.RuleViolation or CollectionError.ConcurrencyConflict =>
                StatusCodes.Status409Conflict,
            _ => throw new InvalidOperationException("The collection result has no recognized error.")
        };

        return Results.Problem(statusCode: status, title: result.Message);
    }
}
