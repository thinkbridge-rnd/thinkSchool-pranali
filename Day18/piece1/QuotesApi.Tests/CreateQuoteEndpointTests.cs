using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.BackgroundJobs;

namespace QuotesApi.Tests;

public sealed class CreateQuoteEndpointTests : IDisposable
{
    private const string Email = "tester@example.com";
    private const string Password = "only-used-by-this-test";

    // A new SQLite file for each run, so the test never touches quotes.db.
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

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
        await using var factory = CreateFactory(sender);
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

    public void Dispose() => File.Delete(_databasePath);

    private WebApplicationFactory<Program> CreateFactory(FakeSender sender) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Not Development, so this machine's user secrets are not read.
            builder.UseEnvironment("Testing");
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:DefaultConnection",
                $"Data Source={_databasePath};Pooling=False");
            builder.UseSetting("Jwt:SigningKey", $"test-only-{Guid.NewGuid():N}{Guid.NewGuid():N}");
            builder.UseSetting("Seed:Email", Email);
            builder.UseSetting("Seed:Password", Password);
            builder.UseSetting("KeyVault:Uri", "");
            builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", "");

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IQuoteNotificationSender>();
                services.AddSingleton<IQuoteNotificationSender>(sender);
            });
        });

    private static async Task SignInAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<Tokens>();

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
    }

    private sealed record Tokens([property: JsonPropertyName("access_token")] string AccessToken);
}
