using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Tests;

public class QuoteAuthorizationTests(QuotesApiFactory factory) : IClassFixture<QuotesApiFactory>
{
    private static readonly object NewQuote = new { author = "Bob", text = "Hello" };

    [Fact]
    public async Task Post_without_a_token_returns_401()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Policy 1 (claim-based): can-edit-quotes needs the quotes.write scope.
    [Fact]
    public async Task Post_without_the_write_scope_returns_403()
    {
        var client = ClientFor(TestTokens.Create("1", "quotes.read"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Delete_without_the_write_scope_returns_403_even_for_the_owner()
    {
        var quoteId = await AddQuoteAsync(ownerId: "1");
        var client = ClientFor(TestTokens.Create("1"));

        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await QuoteExistsAsync(quoteId));
    }

    // Policy 2 (custom requirement): can-delete-own-quote compares the token's user with the quote's owner.
    [Fact]
    public async Task Delete_someone_elses_quote_returns_403()
    {
        var quoteId = await AddQuoteAsync(ownerId: "2");
        var client = ClientFor(TestTokens.Create("1", "quotes.write"));

        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await QuoteExistsAsync(quoteId));
    }

    [Fact]
    public async Task Delete_a_quote_with_no_owner_returns_403()
    {
        var quoteId = await AddQuoteAsync(ownerId: null);
        var client = ClientFor(TestTokens.Create("1", "quotes.write"));

        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(await QuoteExistsAsync(quoteId));
    }

    [Fact]
    public async Task Delete_own_quote_returns_204()
    {
        var quoteId = await AddQuoteAsync(ownerId: "1");
        var client = ClientFor(TestTokens.Create("1", "quotes.write"));

        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await QuoteExistsAsync(quoteId));
    }

    [Fact]
    public async Task Delete_a_missing_quote_returns_404()
    {
        var client = ClientFor(TestTokens.Create("1", "quotes.write"));

        var response = await client.DeleteAsync("/api/quotes/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Post_saves_the_owner_from_the_token_and_ignores_the_request_body()
    {
        var client = ClientFor(TestTokens.Create("7", "quotes.write"));

        var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Bob", text = "Hello", createdByUserId = "99" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("7", body.GetProperty("createdByUserId").GetString());
    }

    private HttpClient ClientFor(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // Writes straight to the test database, the only way to get a quote owned by someone else.
    private async Task<int> AddQuoteAsync(string? ownerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var quote = new Quote { Author = "Seeded", Text = "Seeded for a test", CreatedByUserId = ownerId };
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
