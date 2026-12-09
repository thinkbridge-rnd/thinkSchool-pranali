using QuotesApi.DTOs;
using QuotesApi.Models;
using QuotesApi.Services;
using QuotesApi.Validators;

namespace QuotesApi.Extensions;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapPost("/", CreateAsync)
            .WithName("CreateCollection")
            .WithSummary("Create a collection")
            .Produces<CollectionResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem();
        group.MapPost("/{id:int}/items", AddItemAsync)
            .WithName("AddCollectionItem")
            .WithSummary("Add an existing quote to a collection")
            .Produces<CollectionResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync)
            .WithName("RemoveCollectionItem")
            .WithSummary("Remove a quote from a collection without deleting the quote")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var errors = CollectionValidator.ValidateCreate(request);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        // CollectionValidator has already rejected a missing OwnerId, so the value is safe here.
        var result = await service.CreateAsync(request.Name, request.OwnerId!.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Ok(ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ICollectionService service,
        CancellationToken cancellationToken)
    {
        var errors = CollectionValidator.ValidateAddItem(request);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        // CollectionValidator has already rejected a missing QuoteId, so the value is safe here.
        var result = await service.AddItemAsync(id, request.QuoteId!.Value, cancellationToken);
        return result.Collection is not null
            ? Results.Ok(ToResponse(result.Collection))
            : ToErrorResponse(result);
    }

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
