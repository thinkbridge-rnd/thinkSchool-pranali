using System.Security.Claims;
using QuotesApi.Authorization;
using QuotesApi.Services;

namespace QuotesApi.Tests;

// Unit tests for the "scp" to "scope" translation alone. No HTTP and no token validation is involved.
public class EntraClaimMappingTests
{
    [Fact]
    public void access_as_user_becomes_a_scope_claim_and_never_quotes_write()
    {
        var principal = Principal(new Claim("scp", "access_as_user"));

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Equal(["access_as_user"], ScopeValues(principal));
        Assert.DoesNotContain("quotes.write", ScopeValues(principal));
    }

    [Fact]
    public void A_space_separated_scp_becomes_one_scope_claim_per_value()
    {
        var principal = Principal(new Claim("scp", "quotes.read  quotes.write"));

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Equal(["quotes.read", "quotes.write"], ScopeValues(principal));
    }

    [Fact]
    public void The_long_Microsoft_claim_type_is_translated_too()
    {
        var principal = Principal(
            new Claim(EntraClaimMapping.MicrosoftScopeClaimType, "quotes.write"));

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Equal(["quotes.write"], ScopeValues(principal));
    }

    [Fact]
    public void A_scope_already_present_is_not_added_twice()
    {
        var principal = Principal(
            new Claim("scope", "quotes.write"),
            new Claim("scp", "quotes.write quotes.write quotes.read"));

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Equal(["quotes.write", "quotes.read"], ScopeValues(principal));
    }

    [Fact]
    public void Calling_the_mapping_twice_does_not_duplicate_claims()
    {
        var principal = Principal(new Claim("scp", "access_as_user"));

        EntraClaimMapping.AddStandardScopeClaims(principal);
        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Equal(["access_as_user"], ScopeValues(principal));
    }

    [Fact]
    public void A_principal_without_scp_is_left_unchanged()
    {
        var principal = Principal(new Claim("sub", "1"));

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Empty(ScopeValues(principal));
    }

    [Fact]
    public void A_principal_without_an_identity_does_not_throw()
    {
        var principal = new ClaimsPrincipal();

        EntraClaimMapping.AddStandardScopeClaims(principal);

        Assert.Empty(ScopeValues(principal));
    }

    private static ClaimsPrincipal Principal(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "test"));

    private static string[] ScopeValues(ClaimsPrincipal principal) =>
        principal.FindAll(TokenService.ScopeClaimType).Select(c => c.Value).ToArray();
}
