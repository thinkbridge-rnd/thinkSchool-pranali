using System.Net;
using System.Net.Http.Json;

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
}
