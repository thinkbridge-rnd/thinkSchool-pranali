using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace QuotesApi.Tests;

public class AuthenticationTests(QuotesApiFactory factory) : IClassFixture<QuotesApiFactory>
{
    private static readonly object NewQuote = new { author = "Bob", text = "Hello" };

    [Fact]
    public async Task Login_with_valid_credentials_returns_access_refresh_and_expires_in()
    {
        var client = factory.CreateClient();

        var response = await Login(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(body.GetProperty("access_token").GetString()));
        Assert.False(string.IsNullOrEmpty(body.GetProperty("refresh_token").GetString()));
        Assert.Equal(900, body.GetProperty("expires_in").GetInt32());
    }

    [Fact]
    public async Task Expired_token_returns_401_with_invalid_token_challenge()
    {
        var client = ClientFor(TestTokens.CreateExpired("1", "quotes.write"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate,
            header => header.Scheme == "Bearer" &&
                      header.Parameter != null &&
                      header.Parameter.Contains("invalid_token"));
    }

    // Rotation: each refresh returns a new pair and the old refresh token stops working.
    // Reuse: presenting an old refresh token again revokes the whole chain, including the newest token.
    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_the_whole_chain()
    {
        var client = factory.CreateClient();
        var login = await (await Login(client)).Content.ReadFromJsonAsync<JsonElement>();
        var first = login.GetProperty("refresh_token").GetString()!;

        var rotated = await Refresh(client, first);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = (await rotated.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refresh_token").GetString()!;

        // The first token was already replaced, so using it again is treated as a leak.
        var reused = await Refresh(client, first);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        // The newest token belongs to the same chain, so it must now be rejected too.
        var afterReuse = await Refresh(client, second);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    // This token is signed with the INTERNAL test key and has an internal issuer, so it goes to InternalJwt.
    // InternalJwt does not translate "scp" into "scope", so the token has no write scope and gets 403.
    // This is NOT a Microsoft Entra token. The Entra path is tested in EntraAuthorizationTests.
    [Fact]
    public async Task Internal_signed_token_with_scp_access_as_user_is_not_translated_and_gets_403()
    {
        var client = ClientFor(TestTokens.CreateEntra("entra-user-1", "access_as_user"));

        var response = await client.PostAsJsonAsync("/api/quotes", NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static Task<HttpResponseMessage> Login(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/login", new
        {
            email = QuotesApiFactory.SeedEmail,
            password = QuotesApiFactory.SeedPassword
        });

    private static Task<HttpResponseMessage> Refresh(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });

    private HttpClient ClientFor(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
