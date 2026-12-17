using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace Quotes.Tests.Integration.Support;

// Small steps that several test classes need: creating data through the real API,
// logging in as the seed user, and checking a validation ProblemDetails response.
public static class ApiTestHelpers
{
    // Creates a quote through POST /api/quotes as the given user and returns its ID.
    public static async Task<int> CreateQuoteAsync(
        HttpClient client, string ownerId, string author = "Bob", string text = "Hello there")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author, text }),
            Headers =
            {
                Authorization = new AuthenticationHeaderValue(
                    "Bearer", TestTokens.Create(ownerId, "quotes.write"))
            }
        };

        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    public static Task<HttpResponseMessage> LoginAsSeedUserAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/login", new
        {
            email = QuotesApiFactory.SeedEmail,
            password = QuotesApiFactory.SeedPassword
        });

    // Logs in as the seed user, checks it worked, and returns the token response body.
    public static async Task<JsonElement> LoginAsSeedUserAndReadTokensAsync(HttpClient client)
    {
        var response = await LoginAsSeedUserAsync(client);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // A validation failure must be a 400 ProblemDetails that names the field that failed.
    public static async Task ShouldBeValidationProblemForAsync(
        this HttpResponseMessage response, string field)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var contentType = response.Content.Headers.ContentType;
        contentType.Should().NotBeNull("a ProblemDetails response has a body");
        contentType!.MediaType.Should().Be("application/problem+json");

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetInt32().Should().Be(400);
        body.GetProperty("errors").TryGetProperty(field, out _)
            .Should().BeTrue($"the errors should name the '{field}' field");
    }
}
