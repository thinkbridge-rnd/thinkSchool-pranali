using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Quotes.Tests.Integration.Support;

// Small helpers that send real requests to the API, so a test can set up its own data.
public static class TestApi
{
    public sealed record LoginResult(string AccessToken, string RefreshToken);

    // Logs in as the seeded user and returns the tokens.
    public static async Task<LoginResult> LoginAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = QuotesApiFactory.SeedEmail, password = QuotesApiFactory.SeedPassword });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new LoginResult(
            body.GetProperty("access_token").GetString()!,
            body.GetProperty("refresh_token").GetString()!);
    }

    // Creates a quote as the given user and returns its ID.
    public static async Task<int> CreateQuoteAsync(HttpClient client, string ownerId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author = "Bob", text = "Hello there" }),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(ownerId, "quotes.write")) }
        };

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }
}
