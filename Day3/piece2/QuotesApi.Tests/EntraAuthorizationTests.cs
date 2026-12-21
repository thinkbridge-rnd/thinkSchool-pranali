using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Tests;

// Requests through the real EntraJwt scheme and the real policies.
// The token is Entra-shaped (Entra issuer, Entra audience, "scp" claim) but is signed with a TEST key,
// and the factory swaps only the signature check (see QuotesApiFactory). Nothing here calls Microsoft,
// so these tests do not prove that a real Microsoft token is accepted; see EXERCISE.md for the live check.
public class EntraAuthorizationTests(QuotesApiFactory factory) : IClassFixture<QuotesApiFactory>
{
    private static readonly object NewQuote = new { author = "Bob", text = "Hello" };

    private EntraIdSettings Entra =>
        factory.Services.GetRequiredService<IOptions<EntraIdSettings>>().Value;

    // Authenticated, but access_as_user is not quotes.write, so the write policy refuses it.
    [Fact]
    public async Task Entra_access_as_user_authenticates_but_gets_403_on_post()
    {
        var client = ClientFor(EntraToken("entra-user-1", "access_as_user"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Entra_token_without_a_write_scope_gets_403_on_post()
    {
        var client = ClientFor(EntraToken("entra-user-1", "quotes.read"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Read-only means the Entra user cannot delete either, even a quote they own.
    [Fact]
    public async Task Entra_access_as_user_gets_403_on_delete_and_the_quote_stays()
    {
        var quoteId = await AddQuoteAsync(ownerId: "entra-user-1");
        var client = ClientFor(EntraToken("entra-user-1", "access_as_user"));

        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await QuoteExistsAsync(quoteId));
    }

    // Only an explicit quotes.write value in scp grants write access.
    [Fact]
    public async Task Entra_token_with_quotes_write_in_scp_can_create_a_quote()
    {
        var client = ClientFor(EntraToken("entra-user-2", "quotes.read quotes.write"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("entra-user-2", body.GetProperty("createdByUserId").GetString());
    }

    // Token validation still runs on the Entra path: a wrong audience is refused before any policy.
    [Fact]
    public async Task Entra_token_with_the_wrong_audience_returns_401()
    {
        var token = TestTokens.CreateEntraShaped(
            "entra-user-3", "quotes.write", Entra.Authority, "api://some-other-app");
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_post_still_returns_401()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private string EntraToken(string userId, string scp) =>
        TestTokens.CreateEntraShaped(userId, scp, Entra.Authority, Entra.Audience);

    private HttpClient ClientFor(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<int> AddQuoteAsync(string? ownerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var quote = Quote.Create("Seeded", "Seeded for an Entra test", ownerId).Quote!;
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();

        return quote.Id;
    }

    private async Task<bool> QuoteExistsAsync(int id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        return await db.Quotes.FindAsync(id) is not null;
    }
}
