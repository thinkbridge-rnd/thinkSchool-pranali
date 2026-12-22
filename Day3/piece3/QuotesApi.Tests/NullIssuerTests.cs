using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;

namespace QuotesApi.Tests;

// A JWT whose "iss" is missing or null must be rejected with 401, not 500.
// The token is signed with the test key, so the only thing wrong with it is the issuer.
public class NullIssuerTests(QuotesApiFactory factory) : IClassFixture<QuotesApiFactory>
{
    private static readonly object NewQuote = new { author = "Bob", text = "Hello" };

    [Fact]
    public async Task Token_with_no_iss_claim_returns_401()
    {
        var token = CreateSignedToken(
            """{"sub":"1","scope":"quotes.write","aud":"QuotesApi.Tests.Clients","exp":EXP}""");

        var response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_with_null_iss_claim_returns_401()
    {
        var token = CreateSignedToken(
            """{"sub":"1","scope":"quotes.write","aud":"QuotesApi.Tests.Clients","exp":EXP,"iss":null}""");

        var response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Scheme selection itself: the null-issuer branch must return InternalJwt, not throw.
    [Theory]
    [InlineData("""{"sub":"1","scope":"quotes.write","aud":"QuotesApi.Tests.Clients","exp":EXP}""")]
    [InlineData("""{"sub":"1","scope":"quotes.write","aud":"QuotesApi.Tests.Clients","exp":EXP,"iss":null}""")]
    public void SelectScheme_with_no_issuer_returns_InternalJwt(string payloadTemplate)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer " + CreateSignedToken(payloadTemplate);

        var scheme = AuthSchemes.SelectScheme(context);

        Assert.Equal(AuthSchemes.Internal, scheme);
    }

    [Fact]
    public void SelectScheme_with_an_entra_issuer_still_returns_EntraJwt()
    {
        // Control case: the guard must not change normal Entra routing.
        var token = CreateSignedToken(
            """{"sub":"1","scp":"quotes.write","iss":"https://login.microsoftonline.com/2d0a4faa-ad8c-4c99-b1ec-b7604d914ea0/v2.0","exp":EXP}""");
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer " + token;

        var scheme = AuthSchemes.SelectScheme(context);

        Assert.Equal(AuthSchemes.Entra, scheme);
    }

    private async Task<HttpResponseMessage> PostQuoteAsync(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.PostAsJsonAsync("/api/quotes", NewQuote);
    }

    // Builds an HS256 JWT by hand, so the payload can omit "iss" or set it to null.
    // {EXP} in the template becomes a time five minutes from now.
    private static string CreateSignedToken(string payloadTemplate)
    {
        var exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        var payload = payloadTemplate.Replace("EXP", exp.ToString());

        var header = Base64UrlEncoder.Encode("""{"alg":"HS256","typ":"JWT"}""");
        var body = Base64UrlEncoder.Encode(payload);
        var signingInput = $"{header}.{body}";

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(QuotesApiFactory.Key));
        var signature = Base64UrlEncoder.Encode(
            hmac.ComputeHash(Encoding.ASCII.GetBytes(signingInput)));

        return $"{signingInput}.{signature}";
    }
}
