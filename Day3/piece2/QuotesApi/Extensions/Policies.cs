namespace QuotesApi.Extensions;

public static class Policies
{
    // Rule: logged in and holding the quotes.write scope.
    public const string CanEditQuotes = "can-edit-quotes";

    public const string QuotesWriteScope = "quotes.write";
}
