using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;
using Serilog.Events;

namespace Quotes.Tests.Integration;

// Checks that every log line our code writes during a request carries that request's
// HttpContext.TraceIdentifier as "TraceId" (pushed by TraceIdLogContextMiddleware).
[Collection(SqlServerCollection.Name)]
public class LoggingCorrelationTests
{
    private static readonly object ValidQuote = new { author = "Bob", text = "Hello there" };

    private readonly SqlServerFixture _sql;

    public LoggingCorrelationTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task CreateQuote_AllApplicationLogs_CarryTheRequestTraceIdentifier()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act: creating a quote logs twice from QuoteRepository ("Creating quote", "Quote created").
        var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var traceIdentifier = factory.RequestRecorder.Requests.Single(r => r.Path == "/api/quotes").TraceIdentifier;
        var events = factory.LogSink.ApplicationEventsFor("/api/quotes");

        events.Should().HaveCountGreaterThanOrEqualTo(2);
        AssertAllCarry(events, traceIdentifier);
    }

    [Fact]
    public async Task TwoRequests_GetDifferentTraceIds()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

        // Act: two separate requests, each logging at least twice from our code.
        var create = await client.PostAsJsonAsync("/api/quotes", ValidQuote);
        var quoteId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var delete = await client.DeleteAsync($"/api/quotes/{quoteId}");

        // Assert
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var requests = factory.RequestRecorder.Requests;
        var createTraceIdentifier = requests.Single(r => r.Path == "/api/quotes").TraceIdentifier;
        var deleteTraceIdentifier = requests.Single(r => r.Path == $"/api/quotes/{quoteId}").TraceIdentifier;

        var createEvents = factory.LogSink.ApplicationEventsFor("/api/quotes");
        var deleteEvents = factory.LogSink.ApplicationEventsFor($"/api/quotes/{quoteId}");

        createEvents.Should().HaveCountGreaterThanOrEqualTo(2);
        deleteEvents.Should().HaveCountGreaterThanOrEqualTo(2);
        AssertAllCarry(createEvents, createTraceIdentifier);
        AssertAllCarry(deleteEvents, deleteTraceIdentifier);

        createTraceIdentifier.Should().NotBe(deleteTraceIdentifier);
    }

    // Every event has a TraceId, they are all the same, and it is the request's
    // HttpContext.TraceIdentifier, not the W3C/Activity trace id Serilog records separately.
    private static void AssertAllCarry(IReadOnlyList<LogEvent> events, string traceIdentifier)
    {
        traceIdentifier.Should().NotBeNullOrEmpty();

        var traceIds = events.Select(e => InMemoryLogSink.StringProperty(e, "TraceId")).ToList();
        traceIds.Should().AllSatisfy(id => id.Should().NotBeNullOrEmpty());
        traceIds.Distinct().Should().ContainSingle().Which.Should().Be(traceIdentifier);

        events.Should().OnlyContain(e =>
            e.TraceId == null || e.TraceId.Value.ToHexString() != traceIdentifier);
    }
}
