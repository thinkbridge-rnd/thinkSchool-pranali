using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

// HTTP endpoints for collections. They never change items directly; the service and aggregate do.
public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapGet("/{id:int}", GetAsync);
        group.MapPost("/", CreateAsync);
        group.MapPost("/{id:int}/items", AddItemAsync);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync);

        return app;
    }

    // GET /api/collections/{id} -> 200 or 404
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

    // POST /api/collections -> 201 with a Location header, or 400
    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        // Nullable in the DTO so a missing ownerId is caught here instead of becoming 0.
        if (request.OwnerId is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ownerId"] = ["Owner ID is required."]
            });
        }

        var result = await service.CreateAsync(request.Name, request.OwnerId.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Created($"/api/collections/{result.Collection.Id}", ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

    // POST /api/collections/{id}/items -> 200, 400, 404 or 409
    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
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

        var result = await service.AddItemAsync(id, request.QuoteId.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Ok(ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

    // DELETE /api/collections/{id}/items/{quoteId} -> 204, 404 or 409
    private static async Task<IResult> RemoveItemAsync(
        int id,
        int quoteId,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var result = await service.RemoveItemAsync(id, quoteId, cancellationToken);
        return result.Collection is not null
            ? Results.NoContent()
            : ToErrorResponse(result);
    }

    // Turns the aggregate into the JSON shape we return.
    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items.Select(item =>
                new CollectionItemResponse(item.QuoteId, item.AddedAt)).ToArray());

    // Maps each error to its HTTP status code.
    private static IResult ToErrorResponse(CollectionResult result)
    {
        var status = result.Error switch
        {
            CollectionError.InvalidInput => StatusCodes.Status400BadRequest,
            CollectionError.CollectionNotFound or CollectionError.QuoteNotFound or
                CollectionError.ItemNotFound => StatusCodes.Status404NotFound,
            CollectionError.RuleViolation or CollectionError.ConcurrencyConflict =>
                StatusCodes.Status409Conflict,
            _ => throw new InvalidOperationException("The collection result has no recognized error.")
        };

        return Results.Problem(statusCode: status, title: result.Message);
    }
}
