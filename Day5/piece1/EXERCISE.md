# Day 5 – Piece 1: Diagnose a Slow Endpoint Using Traces

## Objective

Introduce a deliberate slow operation into the Quotes API, find it using distributed
traces in Jaeger, write down the diagnosis, fix it, and confirm with a new trace that the
slow span is gone.

This piece is a copy of `Day4/piece6` (the latest Quotes API, which already has OpenTelemetry
tracing with an OTLP exporter). Day 4 is unchanged. No new packages were added.

## Endpoint used

`GET /api/quotes?page=1&size=10`, which Jaeger names `GET /api/quotes/`.

- It needs no authentication, so it is easy to call many times.
- Its repository method, `QuoteRepository.GetQuotesAsync`, is used by this endpoint only, so
  the delay affects nothing else.

## How the intentional delay was introduced

File: `QuotesApi/Repositories/QuoteRepository.cs`

1. `QuotesApiTelemetry` (the existing singleton that owns the `QuotesApi` ActivitySource) was
   injected into the repository's primary constructor. No DI registration change was needed.
2. `GetQuotesAsync` starts a custom span, `quotes.list`, with the tags `page` and `size`.
   The span covers the whole method, so the EF Core query span becomes its child.
3. A temporary blocking delay was added before the EF Core query:

```csharp
using var activity = telemetry.ActivitySource.StartActivity("quotes.list");
activity?.SetTag("page", page);
activity?.SetTag("size", size);

logger.LogInformation(
    "Fetching quotes for page {Page} with size {Size}",
    page, size);

// DAY 5 DIAGNOSIS EXERCISE (TEMPORARY): intentional 1.5 s blocking delay so the slow
// span shows up in Jaeger. Remove this line in the fix commit.
Thread.Sleep(1500);

return await db.Quotes
    .OrderBy(q => q.Id)
    .Skip((page - 1) * size)
    .Take(size)
    .ToListAsync(cancellationToken);
```

The API was run locally in Development, which sends traces over OTLP to Jaeger at
`http://localhost:4317`, and the endpoint was called several times.

## Before the fix: Jaeger findings

Trace `96609400865fe2c033db77ec627b17b1`, 11 December 2026, service `QuotesApi`:

| Span | Kind | Duration | Starts at | Details |
|---|---|---|---|---|
| `GET /api/quotes/` | Server | **1.5 s** | 0 | HTTP 200, whole request |
| `quotes.list` | Internal | **1.5 s** | 836 µs | `page = 1`, `size = 10`, source `QuotesApi` |
| `main` (EF Core) | Client | **2.6 ms** | 1.51 s | `db.system = sqlite`, `SELECT … FROM "Quotes" … ORDER BY "q"."Id" LIMIT @p0 OFFSET @p` |

The trace has 1 service, 3 spans and depth 3: server span → `quotes.list` → database span.

### Why the database was not the bottleneck

- The database span took **2.6 ms**, about 0.2 % of the 1.5 s request.
- It is the **only** child of `quotes.list`, and it starts **1.51 s** after the trace begins.
  So `quotes.list` spent about 1.5 s doing something *before* the query was even sent.
- The server span and `quotes.list` have almost the same duration, so the time is inside
  `quotes.list` and not in routing, authentication or serialization.

That leaves the code in `GetQuotesAsync` that runs before the query: the `Thread.Sleep(1500)`.

**Endpoint duration versus span duration:** the server span is the total time of the request.
Each child span shows the time of one step. Time in a span that none of its children explains
("self time") is time spent in that span's own code, which is what pointed at the delay here.

### Evidence (before the fix)

**Trace overview:** request, `quotes.list` and the database span on the timeline:

![Before the fix: GET /api/quotes/ trace, 1.5 s](evidence/before-slow-trace.png)

**`quotes.list` span detail:** 1.5 s, `page = 1`, `size = 10`, with the 2.6 ms database span below it:

![Before the fix: quotes.list span detail](evidence/before-span-detail.png)

## Diagnosis note

> `GET /api/quotes/` took about 1.5 s per request. In Jaeger, trace
> `96609400865fe2c033db77ec627b17b1` shows three spans: the ASP.NET Core server span (1.5 s),
> the custom `quotes.list` span (1.5 s) and its only child, the EF Core SQLite query (2.6 ms),
> which starts about 1.51 s into the trace. Almost all of the time is spent inside
> `quotes.list` but outside the database call, so the bottleneck is application code in
> `QuoteRepository.GetQuotesAsync` that runs before the query. The cause is a synchronous
> `Thread.Sleep(1500)`, which also blocks a thread-pool thread. Removing it should bring the
> request back to milliseconds.

## The fix

File: `QuotesApi/Repositories/QuoteRepository.cs`, method `GetQuotesAsync`.

Removed:

```csharp
// DAY 5 DIAGNOSIS EXERCISE (TEMPORARY): intentional 1.5 s blocking delay so the slow
// span shows up in Jaeger. Remove this line in the fix commit.
Thread.Sleep(1500);
```

Kept:

- The `quotes.list` span and its `page` and `size` tags, so the improvement can be seen in
  the same span. The comment above the span now reads "including the EF Core query" instead
  of mentioning the delay.
- The logging, the EF Core query and the cancellation token, unchanged.

## After the fix: verification

After the fix, the API was run again with the same setup and `GET /api/quotes?page=1&size=10`
was called 20 times. Measurements from Jaeger, after-fix trace
`278aa601f44b9301a36f7558adb00b64` (11 December 2026):

| | Before the fix | After the fix |
|---|---|---|
| Trace id | `96609400865fe2c033db77ec627b17b1` | `278aa601f44b9301a36f7558adb00b64` |
| `GET /api/quotes/` (whole trace) | 1.5 s | **2.2 ms** |
| `quotes.list` span | 1.5 s | **1.8 ms** |
| `main` (EF Core SQLite query) | 2.6 ms | **about 627 µs** |
| HTTP status | 200 | **200** |
| Total spans | 3 | **3** |

**Result:** removing `Thread.Sleep(1500)` eliminated the artificial blocking delay. The
request dropped from 1.5 s to 2.2 ms, and `quotes.list` from 1.5 s to 1.8 ms. The trace still
has the same three spans (server span → `quotes.list` → database span) and still returns 200,
so the instrumentation and the endpoint's behaviour are unchanged: only the delay is gone.

Before the fix, about 1.5 s of `quotes.list` was "self time" that no child span explained.
After the fix, `quotes.list` takes 1.8 ms, of which about 627 µs is the database query. The
remaining time, roughly 1.2 ms, is the normal work of the method itself (logging, building
and running the EF Core query, and reading the results), not a delay. The database was never
the problem: it took a few milliseconds before and after, and its small difference (2.6 ms
compared with about 627 µs) is normal run-to-run variation, not part of the fix.

### Build and tests

| Check | Result |
|---|---|
| Build | Succeeded |
| Integration tests | **49 passed, 0 failed, 0 skipped** |
| Test duration | 75.1 s |

All 49 integration tests (the suite copied from Day 4 Piece 6) pass with the fix in place.

### Evidence (after the fix)

**Trace overview:** trace `278aa601…`, 2.2 ms, 3 spans, with `quotes.list` at 1.8 ms and the
database span at 627 µs:

![After the fix: GET /api/quotes/ trace, 2.2 ms](evidence/after-slow-trace.png)

**`quotes.list` span detail:** 1.8 ms, `page = 1`, `size = 10`:

![After the fix: quotes.list span detail](evidence/after-span-detail.png)

## Optional: finding slow requests in Application Insights

This exercise only needs Jaeger. If the API is sending telemetry to Application Insights (Day 4
Piece 5), the same problem can be found with KQL:

```kusto
// Slowest GET /api/quotes requests in the last hour
requests
| where timestamp > ago(1h)
| where name has "GET /api/quotes"
| project timestamp, name, duration, resultCode, operation_Id
| order by duration desc
| take 20
```

```kusto
// The quotes.list span and the database call for one slow request
dependencies
| where operation_Id == "<operation_Id from the query above>"
| project timestamp, name, type, target, duration
| order by timestamp asc
```

`duration` is in milliseconds, and `operation_Id` is the same W3C trace id that Jaeger shows.

## Thread.Sleep compared with an EF Core N+1 query

`Thread.Sleep(1500)` was chosen because it is predictable (always 1.5 s), sits in one place,
and is removed by deleting one line, so the slow span is unmistakable. An N+1 query is more
realistic, but on a small local SQLite database its many short database spans rarely add up
to a visible delay, and it needs more code changes. In real code, a wait inside `async` code
should use `await Task.Delay(...)`, because `Thread.Sleep` blocks a thread-pool thread.
