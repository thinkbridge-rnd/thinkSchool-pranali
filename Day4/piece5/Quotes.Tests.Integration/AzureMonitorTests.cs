using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using Quotes.Tests.Integration.Support;
using QuotesApi.Telemetry;

namespace Quotes.Tests.Integration;

// Runs the API with Application Insights switched on (fake connection string, nothing leaves the
// machine) and checks that the existing tracing still works and nothing is duplicated.
[Collection(SqlServerCollection.Name)]
public class AzureMonitorTests
{
    // Zero instrumentation key; ingestion and live endpoints point at a closed local port.
    private const string FakeConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;" +
        "IngestionEndpoint=http://127.0.0.1:9/;LiveEndpoint=http://127.0.0.1:9/";

    private const string EfCoreSource = "OpenTelemetry.Instrumentation.EntityFrameworkCore";

    private readonly SqlServerFixture _sql;

    public AzureMonitorTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task WithAzureMonitor_GetQuote_HasOneServerSpanAndOneDatabaseSpan()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql, FakeConnectionString);
        await using var app = WithOfflineAzureMonitor(factory, logs: null);
        var client = app.CreateClient();
        var quoteId = await TestApi.CreateQuoteAsync(client, "1");
        var trace = new TestTrace();

        // Act
        var response = await client.SendAsync(trace.Request(HttpMethod.Get, $"/api/quotes/{quoteId}"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var spans = await factory.Spans.WaitForTraceAsync(trace.TraceId);

        var server = spans.Should().ContainSingle(s => s.Kind == ActivityKind.Server).Subject;
        server.ParentSpanId.Should().Be(trace.ParentSpanId);

        // EF Core instrumentation is kept, and the distro's own SqlClient instrumentation
        // does not add a second span for the same query.
        var clientSpans = spans.Where(s => s.Kind == ActivityKind.Client).ToList();
        var found = string.Join(" | ", clientSpans.Select(s =>
            $"{s.Source.Name}: {s.DisplayName}, id={s.SpanId}, parent={s.ParentSpanId}"));
        var db = clientSpans.Should().ContainSingle("the client spans were {0}", found).Subject;
        db.Source.Name.Should().Be(EfCoreSource);
        db.ParentSpanId.Should().Be(server.SpanId);
    }

    [Fact]
    public async Task WithAzureMonitor_Refresh_KeepsCustomSpanAndSendsLogsWithTheTraceId()
    {
        // Arrange
        var logs = new ConcurrentQueue<(string Category, ActivityTraceId TraceId)>();
        await using var factory = new QuotesApiFactory(_sql, FakeConnectionString);
        await using var app = WithOfflineAzureMonitor(factory, logs);
        var client = app.CreateClient();
        var loginTrace = new TestTrace();
        var refreshTrace = new TestTrace();

        // Act: login logs "User {UserId} logged in" from AuthService; refresh creates our custom span.
        var loginResponse = await client.SendAsync(loginTrace.Request(HttpMethod.Post, "/api/auth/login",
            JsonContent.Create(new { email = QuotesApiFactory.SeedEmail, password = QuotesApiFactory.SeedPassword })));
        var loginBody = await loginResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var response = await client.SendAsync(refreshTrace.Request(HttpMethod.Post, "/api/auth/refresh",
            JsonContent.Create(new { refresh_token = loginBody.GetProperty("refresh_token").GetString() })));

        // Assert: our own span still comes from the QuotesApi ActivitySource.
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var spans = await factory.Spans.WaitForTraceAsync(refreshTrace.TraceId);
        var refresh = spans.Should().ContainSingle(s => s.OperationName == "auth.refresh_token").Subject;
        refresh.Source.Name.Should().Be(QuotesApiTelemetry.SourceName);
        refresh.GetTagItem("outcome").Should().Be("rotated");

        // Serilog forwards to the OpenTelemetry logger used by Application Insights. The login log
        // record carries that request's W3C trace id, so logs and traces are linked, and it arrives
        // exactly as many times as Serilog wrote it (no duplicates).
        var serilogCount = factory.LogSink.ApplicationEventsFor("/api/auth/login")
            .Count(e => InMemoryLogSink.StringProperty(e, "SourceContext") == "QuotesApi.Services.AuthService");
        serilogCount.Should().BeGreaterThan(0);
        logs.Count(l => l.Category == "QuotesApi.Services.AuthService" && l.TraceId == loginTrace.TraceId)
            .Should().Be(serilogCount);
    }

    // No live metrics and no offline storage on disk; optionally capture OpenTelemetry log records.
    private static WebApplicationFactory<Program> WithOfflineAzureMonitor(
        QuotesApiFactory factory, ConcurrentQueue<(string, ActivityTraceId)>? logs) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Configure<AzureMonitorOptions>(options =>
            {
                options.EnableLiveMetrics = false;
                options.DisableOfflineStorage = true;
                // The distro's default sampler limits traces per second, which dropped a test's
                // request when several ran back to back. Keep every trace in tests.
                options.TracesPerSecond = null;
                options.SamplingRatio = 1.0F;
            });

            if (logs is not null)
            {
                services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(new LogCapture(logs)));
            }
        }));

    // Copies the two values the test needs; LogRecord objects are reused by the SDK.
    private sealed class LogCapture(ConcurrentQueue<(string, ActivityTraceId)> logs) : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data) => logs.Enqueue((data.CategoryName ?? "", data.TraceId));
    }
}
