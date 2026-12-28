using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using QuotesApi.Tests.Support;

namespace QuotesApi.Tests;

public sealed class CreateQuoteEndpointTests
{
    [Fact]
    public async Task Post_returns_201_without_waiting_for_the_notification()
    {
        // The notification cannot finish until the test releases it.
        var release = Wait.Signal();
        var finished = Wait.Signal();
        var sender = new FakeSender(async (_, token) =>
        {
            await release.Task.WaitAsync(token);
            finished.SetResult();
        });
        await using var factory = new QuotesApiFactory(sender);
        using var client = factory.CreateClient();
        await SignInAsync(client);

        using var response = await client
            .PostAsJsonAsync("/api/quotes", new { author = "Test", text = "Background job" })
            .WaitAsync(Wait.Limit);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(finished.Task.IsCompleted);

        // The job really was queued: the worker picked it up, and it completes once released.
        await sender.FirstStarted.Task.WaitAsync(Wait.Limit);
        release.SetResult();
        await finished.Task.WaitAsync(Wait.Limit);
    }

    private static async Task SignInAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { email = QuotesApiFactory.SeedEmail, password = QuotesApiFactory.SeedPassword });
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<Tokens>();

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
    }

    private sealed record Tokens([property: JsonPropertyName("access_token")] string AccessToken);
}
