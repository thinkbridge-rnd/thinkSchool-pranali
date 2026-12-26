using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

public class QuotesEndpointTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    [Fact]
    public async Task GetQuotes_ValidPage_Returns200()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1", author: "Author 1");
        await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1", author: "Author 2");
        await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1", author: "Author 3");

        // Act
        var firstPage = await client.GetAsync("/api/quotes?page=1&size=2");
        var secondPage = await client.GetAsync("/api/quotes?page=2&size=2");

        // Assert
        firstPage.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstAuthors = (await firstPage.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Select(quote => quote.GetProperty("author").GetString());
        firstAuthors.Should().Equal("Author 1", "Author 2");

        secondPage.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondAuthors = (await secondPage.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Select(quote => quote.GetProperty("author").GetString());
        secondAuthors.Should().Equal("Author 3");
    }

    [Fact]
    public async Task GetQuotes_PageZero_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes?page=0&size=10");

        // Assert
        await response.ShouldBeValidationProblemForAsync("pagination");
    }

    [Fact]
    public async Task GetQuoteById_ExistingQuote_Returns200WithQuote()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(
            client, ownerId: "1", author: "Ada", text: "Hello from Ada");

        // Act
        var response = await client.GetAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetInt32().Should().Be(quoteId);
        body.GetProperty("author").GetString().Should().Be("Ada");
        body.GetProperty("text").GetString().Should().Be("Hello from Ada");
    }

    [Fact]
    public async Task GetQuoteById_MissingQuote_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes/999");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PostQuote_NoToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PostQuote_ExpiredToken_Returns401InvalidToken()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateExpired("1", "quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Should().Contain(header =>
            header.Scheme == "Bearer" &&
            header.Parameter != null &&
            header.Parameter.Contains("invalid_token"));
    }

    [Fact]
    public async Task PostQuote_TokenWithoutWriteScope_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.read"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PostQuote_ValidRequest_Returns201AndSetsOwner()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("createdByUserId").GetString().Should().Be("1");
    }

    // Microsoft Entra tokens grant write access with scp: access_as_user instead of scope: quotes.write.
    [Fact]
    public async Task PostQuote_EntraTokenWithAccessAsUser_Returns201()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateEntra("entra-user-1", "access_as_user"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("createdByUserId").GetString().Should().Be("entra-user-1");
    }

    [Fact]
    public async Task PostQuote_EntraTokenWithoutAccessAsUser_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateEntra("entra-user-1", "some_other_scope"));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert: 403, not 401, so the token was accepted and only the permission is missing.
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DeleteQuote_EntraOwner_Returns204()
    {
        // Arrange: the Entra user creates the quote, then deletes it.
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.CreateEntra("entra-user-1", "access_as_user"));
        var create = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var quoteId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PostQuote_AuthorTooShort_Returns400ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));
        var tooShort = new { author = "a", text = "Hello there" };

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", tooShort);

        // Assert
        await response.ShouldBeValidationProblemForAsync("author");
    }

    [Fact]
    public async Task DeleteQuote_NoToken_Returns401AndKeepsQuote()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeleteQuote_NotOwner_Returns403()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("2", "quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // The denied delete must not have removed the quote.
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeleteQuote_Owner_Returns204()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        var client = factory.CreateClient();
        var quoteId = await ApiTestHelpers.CreateQuoteAsync(client, ownerId: "1");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act
        var response = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        // The quote must really be gone.
        (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
