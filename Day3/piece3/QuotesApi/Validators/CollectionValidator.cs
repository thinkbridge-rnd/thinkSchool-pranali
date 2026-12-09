using QuotesApi.DTOs;

namespace QuotesApi.Validators;

public static class CollectionValidator
{
    // An empty dictionary means the request is valid.
    public static Dictionary<string, string[]> ValidateCreate(CreateCollectionRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.OwnerId is null)
        {
            errors["ownerId"] = ["Owner ID is required."];
        }

        return errors;
    }

    public static Dictionary<string, string[]> ValidateAddItem(AddCollectionItemRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.QuoteId is null)
        {
            errors["quoteId"] = ["Quote ID is required."];
        }

        return errors;
    }
}
