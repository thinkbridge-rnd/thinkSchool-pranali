using System.Security.Claims;
using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        // Every collection endpoint needs a signed-in user. Writing also needs write access,
        // and changing a collection needs to be its owner.
        var group = app.MapGroup("/api/collections").RequireAuthorization();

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

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        // The owner comes from the verified token, never from the request body.
        var ownerId = user.OwnerKey();
        if (ownerId is null)
            return Results.Unauthorized();

        var result = await service.CreateAsync(request.Name, ownerId, cancellationToken);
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

        var denied = await CheckOwnerAsync(id, user, service, cancellationToken);
        if (denied is not null)
            return denied;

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
        var denied = await CheckOwnerAsync(id, user, service, cancellationToken);
        if (denied is not null)
            return denied;

        var result = await service.RemoveItemAsync(id, quoteId, cancellationToken);
        return result.Collection is not null
            ? Results.NoContent()
            : ToErrorResponse(result);
    }

    // Returns null when the caller owns the collection; otherwise the response to send.
    private static async Task<IResult?> CheckOwnerAsync(
        int collectionId,
        ClaimsPrincipal user,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var userKey = user.OwnerKey();
        if (userKey is null)
            return Results.Unauthorized();

        var collection = await service.GetAsync(collectionId, cancellationToken);
        if (collection is null)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Collection not found.");

        return string.Equals(collection.OwnerId, userKey, StringComparison.Ordinal)
            ? null
            : Results.Forbid();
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
        if (result.Error is CollectionError.InvalidName or CollectionError.InvalidQuoteId)
        {
            var field = result.Error == CollectionError.InvalidName ? "name" : "quoteId";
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
