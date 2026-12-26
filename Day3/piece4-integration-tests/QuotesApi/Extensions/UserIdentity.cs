using System.Security.Claims;

namespace QuotesApi.Extensions;

public static class UserIdentity
{
    // A subject is only unique within its issuer, so the key holds both. The issuer is one of our
    // two configured values, which contain no '|', so different pairs cannot give the same key.
    // Returns null when the token has no subject.
    public static string? OwnerKey(this ClaimsPrincipal user)
    {
        var subject = user.FindFirst(ClaimTypes.NameIdentifier);

        return string.IsNullOrEmpty(subject?.Value)
            ? null
            : $"{subject.Issuer}|{subject.Value}";
    }
}
