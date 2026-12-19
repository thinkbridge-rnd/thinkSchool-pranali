using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// Characterization tests: they record how the current (Day 7) quote API behaves,
// so the CQRS refactoring can be checked against the same behaviour.
[Collection(SqlServerCollection.Name)]
public class QuotesCharacterizationTests
{
    private static readonly DateTimeOffset SeededCreatedAt = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);

    private readonly SqlServerFixture _sql;

    public QuotesCharacterizationTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task GetQuoteById_ExistingQuote_Returns200WithStoredFields()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient(); // starts the app and runs the migrations

        int quoteId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            var quote = new QuotesApi.Models.Quote
            {
                Author = "Ada",
                Text = "Seeded text",
                CreatedByUserId = "1",
                CreatedAt = SeededCreatedAt
            };
            db.Quotes.Add(quote);
            await db.SaveChangesAsync();
            quoteId = quote.Id;
        }

        // Act
        using var response = await client.GetAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetInt32().Should().Be(quoteId);
        body.GetProperty("author").GetString().Should().Be("Ada");
        body.GetProperty("text").GetString().Should().Be("Seeded text");
        body.GetProperty("createdByUserId").GetString().Should().Be("1");
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(SeededCreatedAt);
    }

    [Fact]
    public async Task PostQuote_ValidRequest_Returns201WithLocationAndBody()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Hello there" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetInt32();
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().EndWith($"/api/quotes/{id}");
        body.GetProperty("author").GetString().Should().Be("Ada");
        body.GetProperty("text").GetString().Should().Be("Hello there");
        body.GetProperty("createdByUserId").GetString().Should().Be("1");
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(factory.Clock.UtcNow);
    }

    [Fact]
    public async Task PostQuote_SurroundingSpaces_IsStoredTrimmed()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "  Ada  ", text = "  Hello there  " });

        // Assert: the response shows the trimmed values...
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        created.GetProperty("author").GetString().Should().Be("Ada");
        created.GetProperty("text").GetString().Should().Be("Hello there");

        // ...and so does the stored row.
        using var stored = await client.GetAsync($"/api/quotes/{created.GetProperty("id").GetInt32()}");
        var storedBody = await stored.Content.ReadFromJsonAsync<JsonElement>();
        storedBody.GetProperty("author").GetString().Should().Be("Ada");
        storedBody.GetProperty("text").GetString().Should().Be("Hello there");
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(100, 1000)]
    public async Task PostQuote_AtLengthBoundaries_Returns201(int authorLength, int textLength)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));
        var request = new { author = new string('a', authorLength), text = new string('t', textLength) };

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("author").GetString()!.Length.Should().Be(authorLength);
        body.GetProperty("text").GetString()!.Length.Should().Be(textLength);
    }

    [Fact]
    public async Task PostQuote_TextTooShort_Returns400WithTextError()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "ab" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(new[] { "text" });
    }

    [Fact]
    public async Task PostQuote_TextTooLong_Returns400WithTextError()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Ada", text = new string('t', 1001) });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(new[] { "text" });
    }

    [Fact]
    public async Task PostQuote_AuthorTooLong_Returns400WithAuthorError()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = new string('a', 101), text = "Hello there" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(new[] { "author" });
    }

    [Fact]
    public async Task PostQuote_WhitespaceOnlyAuthor_Returns400WithAuthorError()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act: three spaces pass the length check but are rejected as blank.
        using var response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "   ", text = "Hello there" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(new[] { "author" });
    }

    [Fact]
    public async Task PostQuote_EmptyBody_Returns400WithBothErrors()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", new { });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(new[] { "author", "text" });
    }

    [Fact]
    public async Task PostQuote_InvalidBodyWithoutUserId_Returns400()
    {
        // Arrange: a valid token with the write scope but no "sub" claim, and an invalid body.
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithoutUserId("quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", new { author = "a", text = "Hello there" });

        // Assert: validation runs before the owner check, so the answer is 400, not 401.
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(new[] { "author" });
    }

    [Fact]
    public async Task PostQuote_ValidBodyWithoutUserId_Returns401()
    {
        // Arrange: the same token as above, but with a valid body.
        await using var factory = new QuotesApiFactory(_sql);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateWithoutUserId("quotes.write"));

        // Act
        using var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Hello there" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
