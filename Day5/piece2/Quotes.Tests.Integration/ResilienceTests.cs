using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Polly.CircuitBreaker;
using Quotes.Tests.Integration.Support;
using QuotesApi.Extensions;
using Serilog.Events;
using Xunit.Abstractions;

namespace Quotes.Tests.Integration;

// Day 5 Piece 6: the Entra ID metadata/signing-key downloads go through a Polly resilience pipeline.
// A scripted handler replaces only the network layer of the "entra-id" client; the real pipeline
// (timeouts, retry, circuit breaker) and the real JWT handler stay in place.
[Collection(SqlServerCollection.Name)]
public class ResilienceTests
{
    private const string ResilienceLogCategory = "QuotesApi.Resilience";
    private static readonly string MetadataUrl =
        $"https://login.microsoftonline.com/{TestEntraTokens.TenantId}/v2.0/.well-known/openid-configuration";
    private static readonly string KeysUrl =
        $"https://login.microsoftonline.com/{TestEntraTokens.TenantId}/discovery/v2.0/keys";

    private readonly SqlServerFixture _sql;
    private readonly ITestOutputHelper _output;

    public ResilienceTests(SqlServerFixture sql, ITestOutputHelper output)
    {
        _sql = sql;
        _output = output;
    }

    [Fact]
    public async Task EntraClient_TwoTransientFailures_RetriesThenSucceeds_AndLogsEachRetry()
    {
        // Arrange: 503, 503, then 200.
        var fake = new ScriptedHandler((_, call) => call <= 2
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK));
        await using var api = new QuotesApiFactory(_sql);
        await using var factory = WithScriptedEntraNetwork(api, fake);
        var client = EntraClient(factory);

        // Act
        var response = await client.GetAsync(MetadataUrl);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        fake.Requests.Should().HaveCount(3, "1 attempt + 2 retries");

        var retries = RetryLogs(api);
        retries.Should().HaveCount(2);
        retries.Should().AllSatisfy(e => e.Level.Should().Be(LogEventLevel.Warning));
        retries.Select(e => e.RenderMessage()).Should().AllSatisfy(m => m.Should().Contain("HTTP 503"));
    }

    [Fact]
    public async Task EntraClient_PersistentFailure_StopsAfterThreeRetries_OpensCircuit_AndDoesNotHideTheFailure()
    {
        // Arrange: always 503.
        var fake = new ScriptedHandler((_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await using var api = new QuotesApiFactory(_sql);
        await using var factory = WithScriptedEntraNetwork(api, fake);
        var client = EntraClient(factory);

        // Act
        var response = await client.GetAsync(MetadataUrl);

        // Assert: the failure is returned to the caller, not swallowed.
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        fake.Requests.Should().HaveCount(4, "1 attempt + 3 retries");
        RetryLogs(api).Should().HaveCount(3);

        var circuitOpened = api.LogSink.EventsFrom(ResilienceLogCategory)
            .Where(e => e.RenderMessage().Contains("opened"))
            .ToList();
        circuitOpened.Should().ContainSingle().Which.Level.Should().Be(LogEventLevel.Error);
        WriteLogs(api);

        // Act 2: while the circuit is open, the next call fails fast without touching the network.
        var secondCall = () => client.GetAsync(MetadataUrl);

        // Assert 2
        await secondCall.Should().ThrowAsync<BrokenCircuitException>();
        fake.Requests.Should().HaveCount(4, "an open circuit sends no request");
    }

    [Fact]
    public async Task EntraToken_MetadataDownloadFailsOnce_JwtHandlerRetriesThroughThePipeline_AndAcceptsToken()
    {
        // Arrange: the first metadata request fails; then metadata and signing keys are served.
        var fake = new ScriptedHandler((request, call) =>
        {
            if (call == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            return request.RequestUri!.AbsoluteUri == KeysUrl ? Json(SigningKeys()) : Json(Metadata());
        });
        await using var api = new QuotesApiFactory(_sql);
        await using var factory = WithScriptedEntraNetwork(api, fake, downloadEntraMetadata: true);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestEntraTokens.Create(audience: TestEntraTokens.ClientId));

        // Act
        var response = await client.PostAsJsonAsync("/api/quotes", new { author = "Bob", text = "Hello there" });

        // Assert: 403 (not 401) means the token was validated with the downloaded keys.
        // Entra users are read-only, so the write itself is still forbidden.
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        fake.Requests.Should().Equal(MetadataUrl, MetadataUrl, KeysUrl);
        RetryLogs(api).Should().ContainSingle()
            .Which.RenderMessage().Should().Contain("HTTP 503");
    }

    // Replaces only the network layer of the "entra-id" client and shortens the backoff for tests.
    // downloadEntraMetadata: undo the factory's preset Entra configuration, so the JWT handler
    // really downloads metadata and keys through the resilient client.
    private static WebApplicationFactory<Program> WithScriptedEntraNetwork(
        QuotesApiFactory api, ScriptedHandler fake, bool downloadEntraMetadata = false) =>
        api.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Resilience:EntraId:RetryBaseDelay", "00:00:00.010");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(ResilienceExtensions.EntraIdHttpClient)
                    .ConfigurePrimaryHttpMessageHandler(() => fake);

                if (downloadEntraMetadata)
                {
                    services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
                        .Configure<IHttpMessageHandlerFactory>((options, handlers) =>
                        {
                            options.Configuration = null;
                            options.BackchannelHttpHandler =
                                handlers.CreateHandler(ResilienceExtensions.EntraIdHttpClient);
                        });
                }
            });
        });

    private static HttpClient EntraClient(WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<IHttpClientFactory>()
            .CreateClient(ResilienceExtensions.EntraIdHttpClient);

    private static IReadOnlyList<LogEvent> RetryLogs(QuotesApiFactory api) =>
        api.LogSink.EventsFrom(ResilienceLogCategory)
            .Where(e => e.MessageTemplate.Text.StartsWith("Retry", StringComparison.Ordinal))
            .ToList();

    private void WriteLogs(QuotesApiFactory api)
    {
        foreach (var e in api.LogSink.EventsFrom(ResilienceLogCategory))
        {
            _output.WriteLine($"[{e.Level}] {e.RenderMessage()}");
        }
    }

    private static object Metadata() => new
    {
        issuer = TestEntraTokens.Issuer,
        jwks_uri = KeysUrl
    };

    private static object SigningKeys()
    {
        var key = JsonWebKeyConverter.ConvertFromRSASecurityKey(TestEntraTokens.SigningKey);
        return new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = key.Kid, n = key.N, e = key.E } } };
    }

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
    };

    // Answers each request with the given function; "call" counts from 1.
    private sealed class ScriptedHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _requests = new();

        public IReadOnlyList<string> Requests => _requests.ToArray();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requests.Enqueue(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(respond(request, _requests.Count));
        }
    }
}
