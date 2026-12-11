using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Quotes.Tests.Integration.Support;
using QuotesApi.Services;
using QuotesApi.Telemetry;

namespace Quotes.Tests.Integration;

// Checks the OpenTelemetry spans the API produces, using the in-memory exporter.
// Each test sends its own "traceparent" header, then reads only the spans of that trace.
[Collection(SqlServerCollection.Name)]
public class TracingTests
{
    private const string EfCoreSource = "OpenTelemetry.Instrumentation.EntityFrameworkCore";
    private const string RefreshSpan = "auth.refresh_token";
    private const string FamilyRevokedEvent = "refresh_token.family_revoked";

    private readonly SqlServerFixture _sql;

    public TracingTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task Refresh_ValidToken_RecordsRefreshSpanWithUserIdAndRotatedOutcome()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);
        var trace = new TestTrace();

        // Act
        var response = await client.SendAsync(trace.Request(HttpMethod.Post, "/api/auth/refresh",
            JsonContent.Create(new { refresh_token = login.RefreshToken })));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var newTokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        var spans = await factory.Spans.WaitForTraceAsync(trace.TraceId);

        var refresh = AssertRefreshSpanUnderServerSpan(spans, trace);
        refresh.GetTagItem("user.id").Should().Be(SubjectOf(login.AccessToken));
        refresh.GetTagItem("outcome").Should().Be("rotated");
        refresh.Events.Should().NotContain(e => e.Name == FamilyRevokedEvent);

        // The token lookup, user lookup and rotation all run inside the refresh span.
        var dbSpans = spans.Where(s => s.Source.Name == EfCoreSource).ToList();
        dbSpans.Should().NotBeEmpty();
        dbSpans.Should().OnlyContain(s => s.ParentSpanId == refresh.SpanId);

        AssertNoSecrets(factory.Spans.Snapshot(),
            login.AccessToken, login.RefreshToken,
            newTokens.GetProperty("access_token").GetString()!,
            newTokens.GetProperty("refresh_token").GetString()!);
    }

    [Fact]
    public async Task Refresh_ReusedToken_RecordsFamilyRevokedEventAndReuseOutcome()
    {
        // Arrange: a first refresh uses up the login refresh token.
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var login = await TestApi.LoginAsync(client);
        var first = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = login.RefreshToken });
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await first.Content.ReadFromJsonAsync<JsonElement>();
        var trace = new TestTrace();

        // Act: send the already-used token again.
        var reuse = await client.SendAsync(trace.Request(HttpMethod.Post, "/api/auth/refresh",
            JsonContent.Create(new { refresh_token = login.RefreshToken })));

        // Assert
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var spans = await factory.Spans.WaitForTraceAsync(trace.TraceId);

        var refresh = AssertRefreshSpanUnderServerSpan(spans, trace);
        refresh.GetTagItem("user.id").Should().Be(SubjectOf(login.AccessToken));
        refresh.GetTagItem("outcome").Should().Be("reuse_detected");
        refresh.Events.Should().ContainSingle(e => e.Name == FamilyRevokedEvent);

        // The family revocation is written to the database inside the refresh span.
        spans.Where(s => s.Source.Name == EfCoreSource).Should().NotBeEmpty()
            .And.OnlyContain(s => s.ParentSpanId == refresh.SpanId);

        AssertNoSecrets(factory.Spans.Snapshot(),
            login.AccessToken, login.RefreshToken,
            rotated.GetProperty("access_token").GetString()!,
            rotated.GetProperty("refresh_token").GetString()!);
    }

    [Fact]
    public async Task GetQuote_RecordsEfCoreDatabaseSpanUnderTheRequestSpan()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var quoteId = await TestApi.CreateQuoteAsync(client, "1");
        var trace = new TestTrace();

        // Act
        var response = await client.SendAsync(trace.Request(HttpMethod.Get, $"/api/quotes/{quoteId}"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var spans = await factory.Spans.WaitForTraceAsync(trace.TraceId);

        // Every span of this request shares the trace id the caller sent.
        spans.Should().OnlyContain(s => s.TraceId == trace.TraceId);

        var server = spans.Should().ContainSingle(s => s.Kind == ActivityKind.Server).Subject;
        server.ParentSpanId.Should().Be(trace.ParentSpanId);

        var db = spans.Should().ContainSingle(s => s.Source.Name == EfCoreSource).Subject;
        db.Kind.Should().Be(ActivityKind.Client);
        db.ParentSpanId.Should().Be(server.SpanId);
        (db.GetTagItem("db.system.name") ?? db.GetTagItem("db.system")).Should().NotBeNull();
        ((db.GetTagItem("db.query.text") ?? db.GetTagItem("db.statement")) as string)
            .Should().Contain("SELECT");
    }

    // The custom span comes from the "QuotesApi" source, is a child of the ASP.NET Core
    // server span, and the server span is a child of the span id the caller sent.
    private static Activity AssertRefreshSpanUnderServerSpan(IReadOnlyList<Activity> spans, TestTrace trace)
    {
        spans.Should().OnlyContain(s => s.TraceId == trace.TraceId);

        var server = spans.Should().ContainSingle(s => s.Kind == ActivityKind.Server).Subject;
        server.ParentSpanId.Should().Be(trace.ParentSpanId);

        var refresh = spans.Should().ContainSingle(s => s.OperationName == RefreshSpan).Subject;
        refresh.Source.Name.Should().Be(QuotesApiTelemetry.SourceName);
        refresh.Kind.Should().Be(ActivityKind.Internal);
        refresh.ParentSpanId.Should().Be(server.SpanId);
        return refresh;
    }

    private static string SubjectOf(string accessToken) =>
        new JsonWebToken(accessToken).Subject;

    // No span name, tag or event tag may contain a token or the stored refresh-token hash.
    private static void AssertNoSecrets(IReadOnlyList<Activity> spans, params string[] tokens)
    {
        var secrets = tokens.Concat(tokens.Select(TokenHasher.Hash)).ToList();

        var texts = spans.SelectMany(s =>
            new[] { s.DisplayName, s.OperationName }
                .Concat(s.TagObjects.Select(t => t.Value?.ToString()))
                .Concat(s.Events.SelectMany(e =>
                    e.Tags.Select(t => t.Value?.ToString()).Append(e.Name))))
            .Where(t => !string.IsNullOrEmpty(t))
            .ToList();

        texts.Should().NotBeEmpty();
        foreach (var secret in secrets)
            texts.Should().NotContain(t => t!.Contains(secret));
    }
}
