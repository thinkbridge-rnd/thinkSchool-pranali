# Day 4 – Piece 3: Serilog with correlation IDs

## Goal

Replace the default .NET logging with Serilog, write structured logs, and give every
log line written during an HTTP request the same request id (`TraceId`), so all lines
of one request can be found together.

This piece is a copy of `Day4/piece2`. Piece 1, Piece 2 and Day 3 are unchanged.

## Packages

Added to `QuotesApi/QuotesApi.csproj`:

| Package | Version | Why |
|---|---|---|
| `Serilog.AspNetCore` | 10.0.0 | Connects Serilog to ASP.NET Core. Brings in `Serilog` 4.4.2 and `Serilog.Settings.Configuration` (settings from `appsettings.json`). |
| `Serilog.Sinks.Console` | 6.1.2 | Writes logs to the console. |
| `Serilog.Expressions` | 5.1.1 | Console template that can show our `TraceId` property (see below). |

`Serilog.AspNetCore` 11.0.1 was tried first. It is built for .NET 11: in this .NET 10
app it pulled in 20 .NET 11 `Microsoft.Extensions.*` and `System.*` packages, including
`System.Text.Json` 11.0.0 with a known high-severity vulnerability. Version 10.0.0 is
the line built for .NET 10 and adds no .NET 11 packages and no new warnings.

## Registration (`Program.cs`)

```csharp
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());
```

- `AddSerilog` replaces the default logging providers. Every existing `ILogger<T>` now
  writes through Serilog without any change to the classes that use it.
- `ReadFrom.Configuration` reads levels and sinks from the `Serilog` section.
- `ReadFrom.Services` adds any sink registered in dependency injection. The tests use
  it to capture log events in memory.
- `Enrich.FromLogContext()` adds properties pushed with `LogContext`, such as `TraceId`.
- There is no global `Log.Logger` and no bootstrap logger. The integration tests start
  a new app host for every test in the same process. A global, "frozen" logger fails on
  the second host; with `AddSerilog` each host has its own logger.

## TraceId middleware

`QuotesApi/Middleware/TraceIdLogContextMiddleware.cs`:

```csharp
public class TraceIdLogContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        using (LogContext.PushProperty("TraceId", context.TraceIdentifier))
        {
            await next(context);
        }
    }
}
```

It is the first middleware in the pipeline:

```csharp
app.UseMiddleware<TraceIdLogContextMiddleware>();
app.UseMiddleware<ExceptionMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
```

- `LogContext` flows with async code, and the `using` block keeps `TraceId` attached
  until the rest of the request has finished.
- Because it runs first, the error log from `ExceptionMiddleware` and logs written
  during authentication also carry the `TraceId`.
- No response header was added. The id is used only in the logs.

## Configuration

`QuotesApi/appsettings.json` (the old `Logging` section was replaced, because Serilog
reads its own `Serilog` section and ignores `Logging`):

```json
"Serilog": {
  "Using": [ "Serilog.Sinks.Console", "Serilog.Expressions" ],
  "MinimumLevel": {
    "Default": "Information",
    "Override": {
      "Microsoft": "Warning",
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore": "Warning",
      "QuotesApi": "Information"
    }
  },
  "Enrich": [ "FromLogContext" ],
  "WriteTo": [
    {
      "Name": "Console",
      "Args": {
        "formatter": {
          "type": "Serilog.Templates.ExpressionTemplate, Serilog.Expressions",
          "template": "{@t:HH:mm:ss} {@l:u3} {TraceId} {SourceContext}: {@m}\n{@x}"
        }
      }
    }
  ]
}
```

`QuotesApi/appsettings.Development.json`:

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Override": {
        "Microsoft.EntityFrameworkCore.Database.Command": "Debug"
      }
    }
  }
}
```

| Category | Level | Effect |
|---|---|---|
| `Microsoft`, `Microsoft.AspNetCore` | Warning | Framework noise hidden; real problems still shown. |
| `QuotesApi` (our code) | Information | Our own log lines are shown. |
| `Microsoft.EntityFrameworkCore` | Warning | No SQL in Production. |
| `Microsoft.EntityFrameworkCore.Database.Command` | Debug, **Development only** | SQL commands are logged while developing. |

`EnableSensitiveDataLogging()` is not used, so SQL parameter values are shown as `'?'`.

### Why `Serilog.Expressions`

The first template used the normal `outputTemplate` with `{TraceId}`. Running the API
showed a value like `81b11eae58c3bb22359975d194b254ee` instead of our
`0HNQMM1E4FQII:00000001`. In Serilog output templates, `TraceId` is a reserved name for
Serilog's built-in W3C/Activity trace id, so it hid our property. In an expression
template, built-in values start with `@` (`@t` time, `@l` level, `@m` message,
`@x` exception), so plain `{TraceId}` means our property.

## Structured logging

Every log call uses a message template with named properties, for example:

```csharp
logger.LogInformation("Fetching quote with ID {QuoteId}", id);
logger.LogInformation("Added quote {QuoteId} to collection {CollectionId}", quoteId, collectionId);
```

`QuoteId` and `CollectionId` are stored as separate, searchable values next to the
message, not just as text inside it. String interpolation
(`$"Fetching quote with ID {id}"`) would turn the value into plain text, so it could not
be searched or filtered by property, and every message would be a different string.

All 22 existing log statements in the API already used named properties, so none had
to be converted. No email addresses, passwords or tokens are logged.

## Console output from one request

Five consecutive lines from one request, `GET /api/quotes/999`, copied from a local run
of the API in Development (SQLite database, with the configuration above). Every line
carries the same `TraceId`, including EF Core's SQL logging:

```text
17:04:41 INF 0HNQMM6A36LQB:00000002 QuotesApi.Repositories.QuoteRepository: Fetching quote with ID 999
17:04:41 DBG 0HNQMM6A36LQB:00000002 Microsoft.EntityFrameworkCore.Database.Command: Creating DbCommand for 'ExecuteReader'.
17:04:41 DBG 0HNQMM6A36LQB:00000002 Microsoft.EntityFrameworkCore.Database.Command: Created DbCommand for 'ExecuteReader' (1ms).
17:04:41 DBG 0HNQMM6A36LQB:00000002 Microsoft.EntityFrameworkCore.Database.Command: Initialized DbCommand for 'ExecuteReader' (1ms).
17:04:41 DBG 0HNQMM6A36LQB:00000002 Microsoft.EntityFrameworkCore.Database.Command: Executing DbCommand [Parameters=[@id='?' (DbType = Int32)], CommandType='Text', CommandTimeout='30']
SELECT "q"."Id", "q"."Author", "q"."CreatedByUserId", "q"."Text"
FROM "Quotes" AS "q"
WHERE "q"."Id" = @id
LIMIT 1
```

The same three requests in Production show only our own lines, with a different
`TraceId` per request and no SQL:

```text
17:04:49 INF 0HNQMM6CI72OL:00000001 QuotesApi.Repositories.QuoteRepository: Fetching quotes for page 1 with size 5
17:04:49 INF 0HNQMM6CI72OL:00000002 QuotesApi.Repositories.QuoteRepository: Fetching quote with ID 999
17:04:49 WRN 0HNQMM6CI72OL:00000003 QuotesApi.Services.AuthService: Failed login attempt
```

Lines written outside a request, such as the database migrations at startup, have an
empty `TraceId` column. That is expected.

## Correlation tests

`Quotes.Tests.Integration/LoggingCorrelationTests.cs`:

| Test | What it proves |
|---|---|
| `CreateQuote_AllApplicationLogs_CarryTheRequestTraceIdentifier` | One `POST /api/quotes` logs at least twice from our code. Every line has a non-empty `TraceId`, they are all the same, and it equals that request's `HttpContext.TraceIdentifier`, not the Activity trace id. |
| `TwoRequests_GetDifferentTraceIds` | A `POST` and a `DELETE` each log at least twice. Each request's lines share one `TraceId`, and the two requests have different ones. |

How the tests work, without changing the API:

- `Support/InMemoryLogSink.cs` is a thread-safe Serilog sink. Each test factory
  registers its own instance, which `ReadFrom.Services` picks up, so no Serilog state is
  shared between tests.
- `Support/TraceIdentifierRecorder.cs` is a test-only startup filter. It runs before the
  app's pipeline and records each request's path and real `HttpContext.TraceIdentifier`.
- Log lines are matched to their request by `RequestPath`, which ASP.NET Core adds to
  every log line of a request on its own. The grouping therefore does not depend on the
  `TraceId` being tested.

The tests were also run against a copy of the API with the middleware line removed.
They failed with "Expected id not to be `<null>` or empty", so they really detect a
missing `TraceId`.

## Results

| | Result |
|---|---|
| Tests | **42 / 42 passing** (40 existing + 2 new) |
| Line coverage | **85.55%** (817 / 955) |
| Branch coverage | **71.52%** (113 / 158) |
| `TraceIdLogContextMiddleware` | **100%** |

## Request correlation in short

A busy API handles many requests at the same time, so their log lines are mixed
together. A correlation id is a value that is the same on every line of one request
and different for every other request. Searching for one `TraceId` then shows exactly
what that request did: which code ran, which SQL it executed and where it failed.

Here the id is ASP.NET Core's `HttpContext.TraceIdentifier`, which looks like
`0HNQMM6A36LQB:00000002` (connection id and request number). It is unique per request
within this app. It is not the W3C trace id used for tracing across several services;
Serilog records that separately.

## Update: security fixes carried forward from Day 4 Pieces 1 and 2

The results above describe the original submission. Later, the security and correctness
fixes now in `Day4/piece1` and `Day4/piece2` were merged into this piece. The Serilog
setup, its configuration, `TraceIdLogContextMiddleware` and the correlation tests are
unchanged.

- Application code: the same fixes as Piece 2. `Program.cs` and `QuotesApi.csproj` keep
  the Serilog registration and packages next to them.
- `QuotesApiFactory` keeps the log sink and request recorder. It now runs the app in the
  `Testing` environment, so tests no longer load `appsettings.Development.json`.
- Entra users with `access_as_user` can now write. See `Day4/piece2/EXERCISE.md` for the
  accepted risk.

| Check (run locally) | Before | After |
|---|---|---|
| Tests | 42 passed | 90 passed |
| Line coverage | 85.55% | 92.37% |
| Branch coverage | 71.52% | 81.25% |
| `TraceIdLogContextMiddleware` coverage | 100% | 100% |

The app was also run locally in Production against SQLite. Each request's log lines carried
its own `TraceId`, the reused refresh token warning was written, and no password, signing
key, email address or token appeared in the log.
