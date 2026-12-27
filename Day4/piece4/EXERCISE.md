# Day 4 – Piece 4: OpenTelemetry distributed tracing

## Goal

Add OpenTelemetry tracing to the Quotes API. Every request produces a trace with spans
for the HTTP request, its EF Core database calls, outgoing HTTP calls and our own
business logic, and the traces can be viewed in Jaeger. Log lines carry the same W3C
trace id, so a log line can be matched to its trace.

This piece is a copy of `Day4/piece3`. Pieces 1–3 and Day 3 are unchanged.

## 1. Packages

Added to `QuotesApi/QuotesApi.csproj`:

| Package | Version | Why |
|---|---|---|
| `OpenTelemetry.Extensions.Hosting` | 1.20.1 | `AddOpenTelemetry()` and the tracer provider in dependency injection. |
| `OpenTelemetry.Instrumentation.AspNetCore` | 1.20.2 | A server span for every incoming request. |
| `OpenTelemetry.Instrumentation.EntityFrameworkCore` | 1.20.2-beta.1 | A span for every EF Core database command (see "Why a beta package"). |
| `OpenTelemetry.Instrumentation.Http` | 1.20.2 | A client span for every outgoing `HttpClient` call. |
| `OpenTelemetry.Exporter.OpenTelemetryProtocol` | 1.20.1 | Sends spans over OTLP, for example to Jaeger. |
| `OpenTelemetry.Exporter.Console` | 1.20.1 | Prints spans to the console, for local debugging only. |

Added to `Quotes.Tests.Integration/Quotes.Tests.Integration.csproj`:

| Package | Version | Why |
|---|---|---|
| `OpenTelemetry.Exporter.InMemory` | 1.20.1 | Collects spans in a list so tests can check them. |

The core packages (`OpenTelemetry`, `OpenTelemetry.Api`,
`OpenTelemetry.Api.ProviderBuilderExtensions`) resolve to 1.20.1.

**Why 1.20.x and not 1.21.0.** OpenTelemetry versions do not follow .NET versions, so
the newest release was checked first. `OpenTelemetry.Api` 1.21.0 depends on
`System.Diagnostics.DiagnosticSource` 11.0.0, a .NET 11 package. This app targets
.NET 10, and the earlier Serilog work showed that .NET 11 packages bring in other .NET 11
packages and new vulnerability warnings. 1.20.x adds no .NET 11 packages.

### Why a beta package for EF Core

The assignment asks for `AddEntityFrameworkCoreInstrumentation()`. That method only
exists in `OpenTelemetry.Instrumentation.EntityFrameworkCore`, and that package has no
stable release: every published version is a beta. `1.20.2-beta.1` is the version
that matches the 1.20.x packages above. It is the only prerelease package in the project.

The stable alternative, `OpenTelemetry.Instrumentation.SqlClient` 1.20.2, was
investigated and not used:

- It is not the same thing. It traces SQL Server commands at the ADO.NET level, so it
  does not replace the required EF Core instrumentation.
- When both were enabled, every database call produced two nested spans: an EF Core span
  with a SqlClient span inside it, for the same command.
- It does not trace SQLite, which the app uses locally.

So the project uses EF Core instrumentation only.

## 2. Instrumentation (`Program.cs`)

```csharp
builder.Services.AddSingleton<QuotesApiTelemetry>();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(QuotesApiTelemetry.SourceName))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(QuotesApiTelemetry.SourceName)
            .AddAspNetCoreInstrumentation()
            .AddEntityFrameworkCoreInstrumentation()
            .AddHttpClientInstrumentation();

        var otlpEndpoint = builder.Configuration["OpenTelemetry:Otlp:Endpoint"];
        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(otlpEndpoint));
        }

        if (builder.Configuration.GetValue<bool>("OpenTelemetry:ConsoleExporter"))
        {
            tracing.AddConsoleExporter();
        }
    });
```

| Instrumentation | Spans it creates |
|---|---|
| ASP.NET Core | One **Server** span per request, for example `POST /api/auth/refresh`. It reads an incoming W3C `traceparent` header, so a caller's trace continues inside the API. |
| EF Core | One **Client** span per database command, with the database system and the SQL text. Parameter values are not recorded, only placeholders such as `@tokenHash`. |
| HttpClient | One **Client** span per outgoing HTTP call, for example the Entra metadata download. |
| `AddSource("QuotesApi")` | Our own spans (see section 4). |

The service name `QuotesApi` is set as a resource, so Jaeger lists the traces under that name.

## 3. Exporters and configuration

`QuotesApi/appsettings.json` (all environments):

```json
"OpenTelemetry": {
  "Otlp": { "Endpoint": "" },
  "ConsoleExporter": false
}
```

`QuotesApi/appsettings.Development.json`:

```json
"OpenTelemetry": {
  "Otlp": { "Endpoint": "http://localhost:4317" }
}
```

- **OTLP exporter.** The endpoint comes from configuration and nothing is hard-coded.
  Only the endpoint is set, so the exporter uses its default protocol, **OTLP over gRPC**,
  which matches port 4317. If the endpoint is empty (the default outside Development),
  no OTLP exporter is added, so the app never tries to reach a collector that is not
  there.
- **Console exporter.** Off by default. Setting `OpenTelemetry:ConsoleExporter` to
  `true` (or the environment variable `OpenTelemetry__ConsoleExporter=true`) prints
  every span to the console. It is added next to OTLP and does not replace it.
- **Tests.** The test factory sets the OTLP endpoint to empty and the console exporter
  to `false`, and adds an in-memory exporter instead (see section 7).

## 4. Custom ActivitySource and the `auth.refresh_token` span

`QuotesApi/Telemetry/QuotesApiTelemetry.cs`:

```csharp
public sealed class QuotesApiTelemetry : IDisposable
{
    public const string SourceName = "QuotesApi";
    public ActivitySource ActivitySource { get; } = new(SourceName);
    public void Dispose() => ActivitySource.Dispose();
}
```

- The `ActivitySource` lives in a **singleton registered in dependency injection**, not
  in a static field. Each app host, including every test host, gets its own instance,
  and it is disposed with the host.
- `AddSource(QuotesApiTelemetry.SourceName)` tells OpenTelemetry to collect it. The
  same constant is used in both places, so the names cannot drift apart.

`AuthService` receives `QuotesApiTelemetry` through its constructor and starts a span
around the whole refresh operation:

```csharp
using var activity = telemetry.ActivitySource.StartActivity("auth.refresh_token");
```

The span is a child of the ASP.NET Core request span. The EF Core spans for the token
lookup, the user lookup and the rotation or revocation are children of this span.
`activity?.` is used everywhere, because `StartActivity` returns `null` when nothing is
listening.

## 5. Span attributes and the reuse event

| Attribute | Value | When |
|---|---|---|
| `user.id` | The user's numeric id, for example `1` | As soon as the stored token is found |
| `outcome` | `unknown_token` | No stored token matches |
| | `reuse_detected` | An already-rotated token is used again |
| | `revoked` | The token was revoked (for example by logout) |
| | `expired` | The token is past its expiry time |
| | `user_not_found` | The token's user no longer exists |
| | `rotated` | Success: the token was exchanged for a new pair |

When a rotated token is reused, the whole token family is revoked, and the span gets an
event:

```csharp
await refreshTokens.RevokeFamilyAsync(stored.FamilyId, now, cancellationToken);
activity?.SetTag("outcome", "reuse_detected");
activity?.AddEvent(new ActivityEvent("refresh_token.family_revoked"));
```

**No secrets in telemetry.** No password, access token, refresh token or token hash is
ever added to a span. The only identity value is the numeric user id. EF Core spans
contain the SQL with parameter placeholders, not the values. The automated tests check
this (section 7).

## 6. Serilog and W3C TraceId correlation

Piece 3's request id (`TraceId`, from `HttpContext.TraceIdentifier`) is kept unchanged.
The console template now also shows the W3C trace id of the current span:

```json
"template": "{@t:HH:mm:ss} {@l:u3} {TraceId}{#if @tr is not null} trace={@tr}{#end} {SourceContext}: {@m}\n{@x}"
```

- `{TraceId}` is our own property: the ASP.NET Core request id.
- `@tr` is Serilog's built-in W3C trace id, taken from the active `Activity`. That is the
  same id that OpenTelemetry exports and Jaeger shows. It is printed only when present,
  so lines written outside a request show no empty `trace=`.

Real output from a local run (Production environment, SQLite, console exporter switched
on with an environment variable). The token-reuse warning and the `auth.refresh_token`
span from the same request carry the same trace id
`6bdffe136b71822d34517fa852b17164`:

```text
18:21:02 WRN 0HNQMNGV1BG6S:00000004 trace=6bdffe136b71822d34517fa852b17164 QuotesApi.Services.AuthService: SECURITY: replaced refresh token reused for user 1, family 281c91d3-a810-40bd-a062-6f39777a67ff. The whole token family was revoked.
Activity.TraceId:            6bdffe136b71822d34517fa852b17164
Activity.SpanId:             066eb9e8f5616c34
Activity.TraceFlags:         Recorded
Activity.ParentSpanId:       8996d0e436875e3a
Activity.DisplayName:        auth.refresh_token
Activity.Kind:               Internal
Activity.StartTime:          2026-12-10T12:51:02.2241001Z
Activity.Duration:           00:00:00.3864759
Activity.Tags:
    user.id: 1
    outcome: reuse_detected
Activity.Events:
    refresh_token.family_revoked [10-12-2026 12:51:02 +00:00]
Instrumentation scope (ActivitySource):
    Name: QuotesApi
```

The parent span `8996d0e436875e3a` is the request's server span, `POST /api/auth/refresh`,
in the same output.

## 7. Automated tracing tests

`Quotes.Tests.Integration/TracingTests.cs` runs against the real API and SQL Server
(Testcontainers), like the other integration tests.

| Test | What it proves |
|---|---|
| `Refresh_ValidToken_RecordsRefreshSpanWithUserIdAndRotatedOutcome` | The `auth.refresh_token` span comes from the `QuotesApi` source, is `Internal`, has `user.id` equal to the access token's `sub` claim and `outcome = rotated`, and has no `refresh_token.family_revoked` event. Parent chain: caller's span → server span → refresh span → every EF Core span. |
| `Refresh_ReusedToken_RecordsFamilyRevokedEventAndReuseOutcome` | Reusing a rotated token gives `outcome = reuse_detected` and exactly one `refresh_token.family_revoked` event. The database spans of the family revocation sit under the refresh span. |
| `GetQuote_RecordsEfCoreDatabaseSpanUnderTheRequestSpan` | `GET /api/quotes/{id}` produces exactly one EF Core span of kind `Client`, whose parent is the server span, with a database-system tag and SQL text containing `SELECT`. All spans share the caller's trace id. |

Both refresh tests also check **every** span the test's API instance recorded,
including the login. No span name, tag value or event tag contains any of the access
tokens, refresh tokens or stored refresh-token hashes used in the test.

How the tests are isolated, without changing the API:

- `Support/SpanCollector.cs` is a thread-safe span list. Each `QuotesApiFactory` has its
  own collector and adds an in-memory exporter for it with
  `ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(Spans))`. There is no
  static or shared exporter.
- `Support/TestTrace.cs` creates a random trace id and span id and sends them as a W3C
  `traceparent` header. OpenTelemetry listens to activities process-wide, so each test
  reads only the spans with its own trace id. This also lets the test check that the
  server span's parent is exactly the span id it sent.
- The server span can finish a moment after the client already has the response, so
  `WaitForTraceAsync` waits (up to 5 seconds) until the server span has arrived.

### Results

Full suite, one run with coverage (`Day4/piece4/coverlet.runsettings`, Migrations excluded):

| | Result |
|---|---|
| Tests | **45 / 45 passing** (42 existing + 3 new) |
| Line coverage | **85.34%** (850 / 996) |
| Branch coverage | **68.54%** (122 / 178) |
| Authentication files | 98.37% lines (301 / 306), 80.00% branches (40 / 50) |
| `Services/AuthService.cs` | 96.7% lines (88 / 91) |

The three uncovered lines in `AuthService.cs` (107–109) are the `user_not_found` path.
No test reaches it, because it needs a valid refresh token whose user has been deleted.
Most of its partial branches are the `activity?.` null case: tracing is always switched
on in the tests, so the "nothing is listening" path never runs.

CI (`.github/workflows/ci.yml`) now runs the Piece 4 test project, with the 70%
line-coverage gate unchanged.

## 8. Jaeger: local setup and verification

Jaeger v2 accepts OTLP directly, so no separate collector is needed.

| Port | Purpose |
|---|---|
| 16686 | Jaeger web UI |
| 4317 | OTLP over gRPC (used by QuotesApi) |
| 4318 | OTLP over HTTP (not used by QuotesApi, but harmless to open) |

**Start Jaeger** (traces are kept in memory and are lost when the container stops):

```powershell
docker run --rm -d --name jaeger -p 16686:16686 -p 4317:4317 -p 4318:4318 jaegertracing/jaeger:2.22.0
```

Use the Jaeger v2 image `jaegertracing/jaeger`, not the old v1 image
`jaegertracing/all-in-one`. If the tag is not found, use the newest tag from the Jaeger
releases page.

**Run the API in Development**, which points OTLP at `http://localhost:4317`:

```powershell
$env:ConnectionStrings__DefaultConnection = "Data Source=$env:TEMP\quotes-jaeger.db"
$env:Jwt__Key = "local-jaeger-check-key-at-least-32-bytes!!"
$env:Seed__Email = "seed@example.com"
$env:Seed__Password = "local-check-password"
dotnet run --project Day4/piece4/QuotesApi --launch-profile http
```

**Send requests** in another terminal: login, one normal refresh, then the same
refresh token again (token reuse, 401):

```powershell
$base = "http://localhost:5183"
$login = Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType 'application/json' -Body '{"email":"seed@example.com","password":"local-check-password"}'
$body  = @{ refresh_token = $login.refresh_token } | ConvertTo-Json
Invoke-RestMethod "$base/api/auth/refresh" -Method Post -ContentType 'application/json' -Body $body
try { Invoke-RestMethod "$base/api/auth/refresh" -Method Post -ContentType 'application/json' -Body $body } catch { $_.Exception.Message }
```

**Verify in Jaeger**

1. Open http://localhost:16686, choose service `QuotesApi`, then click **Find Traces**.
2. Open the second `POST /api/auth/refresh` trace (status 401).
3. Check that the tree is: server span → `auth.refresh_token` → EF Core spans.
4. Check that `auth.refresh_token` has `user.id`, `outcome = reuse_detected` and the
   `refresh_token.family_revoked` event.
5. Optional: copy the `trace=` value from the API's console log line for that request
   into **Lookup by Trace ID**. The same trace opens.

### Screenshots

Both screenshots show the same token-reuse trace, `b59c9c33ccbcb98c2b4ceadd37a3b31c`,
from a local run on 10 December 2026 (SQLite database). The trace has 1 service, 4 spans
and depth 3, and lasted 220 ms:

- `QuotesApi POST /api/auth/refresh`, status **401** (server span)
  - `auth.refresh_token`, 197 ms
    - two EF Core database spans (`sqlite`)

**The `auth.refresh_token` span and a database span**

![auth.refresh_token span with outcome reuse_detected, user.id 1 and the refresh_token.family_revoked event](screenshots/Screenshot%202026-12-10%20185441.png)

- `auth.refresh_token` attributes: `otel.scope.name = QuotesApi`,
  `outcome = reuse_detected`, `span.kind = internal`, `user.id = 1`.
- Events (1): `refresh_token.family_revoked`.
- The database span below it: `db.system = sqlite`,
  `otel.scope.name = OpenTelemetry.Instrumentation.EntityFrameworkCore`,
  `otel.scope.version = 1.20.2-beta.1`, `span.kind = client`.
- Its `db.statement` is the refresh-token lookup with the placeholder `@tokenHash`, not
  the hash value.

**Trace overview with a database span selected**

![Jaeger trace POST /api/auth/refresh: server span, auth.refresh_token and two EF Core spans](screenshots/Screenshot%202026-12-10%20185314.png)

- The span tree and timeline: server span → `auth.refresh_token` → two EF Core spans.
- The first database span (690 µs) runs the `SELECT … FROM "RefreshTokens" … WHERE "r"."TokenHash" = …`
  lookup.
- Resource: `telemetry.sdk.name = opentelemetry`, `telemetry.sdk.version = 1.20.1`.

## Tracing in short

A **trace** is the whole story of one request. It is made of **spans**: timed steps
with a name, attributes and optional events. Each span records its **parent**, which
gives the tree that Jaeger draws. The **W3C `traceparent` header** carries the trace id
and parent span id between services, so a trace can continue across service
boundaries. Logs give the detail, and traces show the structure and timing.
Printing the same W3C trace id in the log lines connects the two.

## Update: security fixes carried forward from Day 4 Pieces 1 to 3

The results above describe the original submission. Later, the security and correctness
fixes from the earlier pieces were merged into this one. The OpenTelemetry setup, the
custom `auth.refresh_token` span, the Serilog setup and the tracing tests are kept.

- The fix for two refresh requests arriving at once added a new way for a refresh to
  fail. It sets `outcome = reuse_detected` and records `refresh_token.family_revoked`,
  like the existing reuse path.
- `AuthService.cs`, `Program.cs`, `QuotesApi.csproj` and `QuotesApiFactory` were merged by
  keeping both the tracing changes and the fixes.
- Entra users with `access_as_user` can now write. See `Day4/piece2/EXERCISE.md` for the
  accepted risk.

| Check (run locally) | Before | After |
|---|---|---|
| Tests | 45 passed | 93 passed |
| Line coverage | 85.34% | 91.94% |

### Traces checked again

The app was run locally in Production against SQLite with the console exporter on. A log
line and the request span it belongs to share the trace id:

```text
20:29:05 INF 0HNR457P5AKCM:00000001 trace=addd799d717b94dde05170bc9d7fa4c6 QuotesApi.Services.AuthService: User 1 logged in

Activity.TraceId:            addd799d717b94dde05170bc9d7fa4c6
Activity.DisplayName:        POST /api/auth/login
```

| `auth.refresh_token` | Duration | Outcome |
|---|---|---|
| First refresh after startup | 94.5 ms | `rotated` |
| Second refresh | 17.7 ms | `rotated` |

The gap between the two points to first-request warm-up. No refresh token appeared in the
output.
