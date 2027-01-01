using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using QuotesApi.Models;

namespace QuotesApi.Authorization;

// Receives the quote as the resource, so it needs no database access.
public sealed class QuoteOwnerHandler(ILogger<QuoteOwnerHandler> logger)
    : AuthorizationHandler<QuoteOwnerRequirement, Quote>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        QuoteOwnerRequirement requirement,
        Quote quote)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);

        // A quote with no owner (created before ownership was tracked) is never deletable here.
        if (!string.IsNullOrEmpty(userId) &&
            string.Equals(userId, quote.CreatedByUserId, StringComparison.Ordinal))
        {
            context.Succeed(requirement);
        }
        else
        {
            logger.LogWarning(
                "User {UserId} was denied access to quote {QuoteId}: not the owner",
                userId, quote.Id);
        }

        return Task.CompletedTask;
    }
}
