using Microsoft.AspNetCore.Authorization;

namespace QuotesApi.Authorization;

// Marker for the rule "only the creator of a quote may delete it". The handler holds the logic.
public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;
