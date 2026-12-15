using System.Security.Claims;

namespace QuotesApi.Extensions;

public static class Policies
{
    // Rule: logged in and holding the quotes.write scope.
    public const string CanEditQuotes = "can-edit-quotes";

    // Rule: logged in and the creator of the quote being acted on.
    public const string CanDeleteOwnQuote = "can-delete-own-quote";

    public const string QuotesWriteScope = "quotes.write";

    // Microsoft Entra ID puts the granted scope in "scp", not "scope".
    public const string EntraWriteScope = "access_as_user";

    // Internal tokens carry "scope: quotes.write". Entra tokens carry "scp: access_as_user".
    public static bool HasWriteAccess(ClaimsPrincipal user)
    {
        if (user.HasClaim(c => c.Type == "scope" && c.Value == QuotesWriteScope))
            return true;

        return user.FindAll(c => c.Type == "scp" ||
                                 c.Type == "http://schemas.microsoft.com/identity/claims/scope")
            .Any(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains(EntraWriteScope));
    }
}
