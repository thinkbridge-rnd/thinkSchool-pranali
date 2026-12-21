namespace QuotesApi.Extensions;

public static class Policies
{
    // Rule: logged in and holding the quotes.write scope.
    // Applied in Program.cs as RequireClaim("scope", "quotes.write").
    public const string CanEditQuotes = "can-edit-quotes";

    // Rule: logged in and the creator of the quote being acted on.
    public const string CanDeleteOwnQuote = "can-delete-own-quote";

    public const string QuotesWriteScope = "quotes.write";
}
