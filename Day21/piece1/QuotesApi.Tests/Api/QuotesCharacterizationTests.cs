using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests.Api;

// Characterization tests: they record how the quote API behaves, so a change in behaviour is noticed.
// Adapted from Day 12 Piece 2. That API has Quote.CreatedAt; this one does not, so it is not checked.
public sealed class QuotesCharacterizationTests
{
    [Fact]
    public async Task GetQuoteById_ExistingQuote_Returns200WithStoredFields()
    {
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient(); // starts the app and runs the migrations

        int quoteId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            var quote = new Quote
            {
                Author = "Ada",
                Text = "Seeded text",
                CreatedByUserId = "1"
            };
            db.Quotes.Add(quote);
            await db.SaveChangesAsync();
            quoteId = quote.Id;
        }

        using var response = await client.GetAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(quoteId, body.GetProperty("id").GetInt32());
        Assert.Equal("Ada", body.GetProperty("author").GetString());
        Assert.Equal("Seeded text", body.GetProperty("text").GetString());
        Assert.Equal("1", body.GetProperty("createdByUserId").GetString());
    }

    [Fact]
    public async Task PostQuote_ValidRequest_Returns201WithLocationAndBody()
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Ada", text = "Hello there" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetInt32();
        Assert.NotNull(response.Headers.Location);
        Assert.EndsWith($"/api/quotes/{id}", response.Headers.Location.ToString());
        Assert.Equal("Ada", body.GetProperty("author").GetString());
        Assert.Equal("Hello there", body.GetProperty("text").GetString());
        Assert.Equal("1", body.GetProperty("createdByUserId").GetString());
    }

    [Fact]
    public async Task PostQuote_SurroundingSpaces_IsStoredTrimmed()
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "  Ada  ", text = "  Hello there  " });

        // The response shows the trimmed values...
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Ada", created.GetProperty("author").GetString());
        Assert.Equal("Hello there", created.GetProperty("text").GetString());

        // ...and so does the stored row.
        using var stored = await client.GetAsync($"/api/quotes/{created.GetProperty("id").GetInt32()}");
        var storedBody = await stored.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Ada", storedBody.GetProperty("author").GetString());
        Assert.Equal("Hello there", storedBody.GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(100, 1000)]
    public async Task PostQuote_AtLengthBoundaries_Returns201(int authorLength, int textLength)
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);
        var request = new { author = new string('a', authorLength), text = new string('t', textLength) };

        using var response = await client.PostAsJsonAsync("/api/quotes", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(authorLength, body.GetProperty("author").GetString()!.Length);
        Assert.Equal(textLength, body.GetProperty("text").GetString()!.Length);
    }

    [Fact]
    public Task PostQuote_TextTooShort_Returns400WithTextError() =>
        AssertValidationErrorsAsync(new { author = "Ada", text = "ab" }, "text");

    [Fact]
    public Task PostQuote_TextTooLong_Returns400WithTextError() =>
        AssertValidationErrorsAsync(new { author = "Ada", text = new string('t', 1001) }, "text");

    [Fact]
    public Task PostQuote_AuthorTooLong_Returns400WithAuthorError() =>
        AssertValidationErrorsAsync(new { author = new string('a', 101), text = "Hello there" }, "author");

    // Three spaces pass the length check but are rejected as blank.
    [Fact]
    public Task PostQuote_WhitespaceOnlyAuthor_Returns400WithAuthorError() =>
        AssertValidationErrorsAsync(new { author = "   ", text = "Hello there" }, "author");

    [Fact]
    public Task PostQuote_EmptyBody_Returns400WithBothErrors() =>
        AssertValidationErrorsAsync(new { }, "author", "text");

    [Fact]
    public async Task PostQuote_InvalidBodyWithoutUserId_Returns400()
    {
        // A valid token with the write scope but no "sub" claim, and an invalid body.
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.BearerWithoutUserId("quotes.write");

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "a", text = "Hello there" });

        // Validation runs before the owner check, so the answer is 400, not 401.
        await AssertProblemAsync(response, "author");
    }

    [Fact]
    public async Task PostQuote_ValidBodyWithoutUserId_Returns401()
    {
        // The same token as above, but with a valid body.
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.BearerWithoutUserId("quotes.write");

        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Ada", text = "Hello there" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // A client signed in as user 1 with permission to write quotes.
    private static HttpClient CreateWriter(QuotesApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = TestTokens.Bearer("1", "quotes.write");
        return client;
    }

    // Posts the body as a writer and expects a 400 that reports exactly these fields.
    private static async Task AssertValidationErrorsAsync(object body, params string[] fields)
    {
        await using var factory = new QuotesApiFactory();
        using var client = CreateWriter(factory);

        using var response = await client.PostAsJsonAsync("/api/quotes", body);

        await AssertProblemAsync(response, fields);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, params string[] fields)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var reported = problem.GetProperty("errors").EnumerateObject().Select(p => p.Name);
        Assert.Equal(fields, reported.Order().ToArray());
    }
}
