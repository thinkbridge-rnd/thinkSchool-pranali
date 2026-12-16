# Day 5 – Piece 6: Polly HTTP Resilience

## Objective

Protect the API's outbound HTTP calls with Polly, using `Microsoft.Extensions.Http.Resilience`:

- 3 retries with jittered exponential backoff;
- a circuit breaker that opens at a 50% failure ratio over 30 seconds;
- a 10-second total timeout;
- a log entry for every retry, with failures never silently swallowed.

Prove it with a test that forces transient failures.

## Where the code lives

The application code is in **`Day5/piece2/QuotesApi`**, the single Quotes API used by every Day 5 piece. Piece 6's changes were made there, in place, instead of copying the API again. Piece 2 as submitted is commit `86f69dc`.

| File | Change |
|---|---|
| `Day5/piece2/QuotesApi/QuotesApi.csproj` | Added `Microsoft.Extensions.Http.Resilience` 10.11.1 (brings Polly.Core 8.4.2) |
| `Day5/piece2/QuotesApi/Extensions/ResilienceExtensions.cs` | **New.** Named client `entra-id` and its resilience pipeline |
| `Day5/piece2/QuotesApi/Extensions/InfrastructureExtensions.cs` | Registers the client and makes the Entra JWT scheme use it |
| `Day5/piece2/QuotesApi/appsettings.json` | Serilog rule `"Polly": "Warning"` |
| `Day5/piece2/Quotes.Tests.Integration/ResilienceTests.cs` | **New.** 3 tests |
| `Day5/piece2/Quotes.Tests.Integration/Support/InMemoryLogSink.cs` | Helper `EventsFrom(category)` for logs written outside a request |

## Which outbound call is protected

The API's own code has no `HttpClient`, `IHttpClientFactory` or calls to other services. It has exactly one real outbound HTTP dependency: **Microsoft Entra ID**.

The `EntraJwt` authentication scheme sets `Authority = https://login.microsoftonline.com/{tenant}/v2.0`. When the first Entra token arrives, the JWT bearer handler downloads two documents through its **backchannel**:

1. the tenant's OpenID metadata (`/.well-known/openid-configuration`);
2. Microsoft's signing keys (`jwks_uri`).

Without them, no Entra token can be validated. Before this piece, that download had no retries. The JWT library then caches the failure, so a single brief Microsoft error could make every Entra login fail until its next refresh attempt. *Inference:* in IdentityModel 8.x this is up to 5 minutes; that figure was not measured.

No artificial outbound call was added.

## Implementation

```csharp
// InfrastructureExtensions.cs
services.AddEntraIdHttpClient();
services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
    .Configure<IOptions<EntraIdSettings>, IHttpMessageHandlerFactory>((bearer, entra, handlers) =>
    {
        // Metadata and signing-key downloads go through the resilient "entra-id" pipeline.
        bearer.BackchannelHttpHandler = handlers.CreateHandler(ResilienceExtensions.EntraIdHttpClient);
        ...
    });
```

Setting `BackchannelHttpHandler` (rather than `Backchannel`) keeps the JWT handler's own `HttpClient` defaults: its user agent, 1-minute client timeout and 10 MB response limit.

Resilience pipeline (`ResilienceExtensions.cs`). The first strategy added is the **outermost**:

```csharp
services.AddHttpClient("entra-id")
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    .AddResilienceHandler("default", (pipeline, context) =>
    {
        pipeline
            .AddTimeout(new HttpTimeoutStrategyOptions { Name = "TotalTimeout", Timeout = TimeSpan.FromSeconds(10), OnTimeout = /* LogError */ })
            .AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = retryDelay,                 // Resilience:EntraId:RetryBaseDelay, default 1 s
                OnRetry = /* LogWarning: "Retry {n} of 3 for entra-id in {ms} ms after {reason}" */
            })
            .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                SamplingDuration = TimeSpan.FromSeconds(30),
                MinimumThroughput = 4,
                OnOpened = /* LogError */, OnHalfOpened = /* LogInformation */, OnClosed = /* LogInformation */
            })
            .AddTimeout(new HttpTimeoutStrategyOptions { Name = "AttemptTimeout", Timeout = TimeSpan.FromSeconds(2) });
    });
```

| Setting | Value | Required or chosen |
|---|---|---|
| Retries | 3, exponential, with jitter | Required |
| Circuit breaker | 50% failure ratio over a 30 s window | Required |
| Total timeout | 10 s, **outermost**, so it caps the whole call including all retries | Required |
| Base delay | 1 s (about 1 + 2 + 4 s of delays, which fits inside 10 s) | Chosen. Polly's default of 2 s gives about 14 s of delays, so the 3rd retry could never run. |
| Per-attempt timeout | 2 s, innermost | Chosen. Stops one hanging attempt from using up the 10 s. |
| `MinimumThroughput` | 4 (= 1 attempt + 3 retries) | Chosen. Polly's default of 100 would never be reached by rare metadata downloads, so the breaker would be decorative. A value of 2 would open the circuit mid-call and cut the 3 retries short. |
| Break duration | 5 s | Polly default |
| Connection lifetime | 5 min | Chosen. The JWT handler keeps this handler for the app's lifetime, so pooled connections are recycled to pick up DNS changes. |

**What gets retried.** Polly's default HTTP rules retry these as transient: `HttpRequestException`, timeouts, `408`, `429` and `5xx`. Retrying is safe here because the calls are idempotent `GET`s.

**Logging and failures.** Every retry is logged as a **Warning** in category `QuotesApi.Resilience`. A circuit opening and the total timeout are logged as **Error**. After the last retry, the failing response or exception goes back to the JWT handler. That handler logs the failure, and the request gets `401`, so nothing is swallowed.

Polly's own logs are limited to Warning with `"Polly": "Warning"`. Without that rule it logs every successful attempt at Information. Its retry and circuit events are Warning or Error, so they remain visible.

## Tests

`Day5/piece2/Quotes.Tests.Integration/ResilienceTests.cs`. A scripted `HttpMessageHandler` replaces **only the network layer** of the `entra-id` client. The real pipeline, the real JWT handler and DI are used. Tests set `Resilience:EntraId:RetryBaseDelay` to 10 ms.

| Test | Scripted responses | Verified |
|---|---|---|
| `EntraClient_TwoTransientFailures_RetriesThenSucceeds_AndLogsEachRetry` | 503, 503, 200 | Final `200`; 3 requests; 2 retry logs at Warning, each "after HTTP 503" |
| `EntraClient_PersistentFailure_StopsAfterThreeRetries_OpensCircuit_AndDoesNotHideTheFailure` | always 503 | Final `503` returned (not hidden); 4 requests (1 + 3 retries); 3 retry logs; 1 "circuit opened" Error. A second call throws `BrokenCircuitException` **without** a new request. |
| `EntraToken_MetadataDownloadFailsOnce_JwtHandlerRetriesThroughThePipeline_AndAcceptsToken` | metadata 503, then metadata and keys served | End to end through the JWT handler. An Entra-signed token gets `403` (authenticated; Entra users are read-only) instead of `401`. Requests were exactly metadata, metadata, keys. 1 retry log. |

### Results

Full suite: **52 passed, 0 failed, 0 skipped**, about 1.3 minutes. That is the 49 existing tests plus the 3 new ones; the existing tests are unaffected.

Retry log lines from the run (`evidences/03-retry-logs.txt`):

```text
WRN  QuotesApi.Resilience: Retry 1 of 3 for entra-id in 10 ms after HTTP 503
WRN  QuotesApi.Resilience: Retry 2 of 3 for entra-id in 8 ms after HTTP 503
WRN  QuotesApi.Resilience: Retry 3 of 3 for entra-id in 12 ms after HTTP 503
ERR  QuotesApi.Resilience: Circuit for entra-id opened for 5 s
WRN  QuotesApi.Resilience: Retry 1 of 3 for entra-id in 7 ms after HTTP 503
WRN  QuotesApi.Resilience: Retry 2 of 3 for entra-id in 19 ms after HTTP 503
WRN  QuotesApi.Resilience: Retry 1 of 3 for entra-id in 12 ms after HTTP 503
```

The delays vary (for example 10, 8 and 12 ms rather than exactly 10, 20 and 40 ms) because of **jitter**.

```powershell
dotnet test Day5\piece2\Quotes.Tests.Integration
```

The tests need Docker Desktop running, because the suite uses SQL Server through Testcontainers.

## Not deployed

These changes are tested locally only. The running Azure app (`ca-quotes-api`) still has the Piece 4 image. Deploying would need `azd deploy`. Note: `azd provision` or `azd up` would also remove the Application Insights setting applied with the CLI in Piece 5.

## Evidence

Files in `evidences/`:

1. `01-resilience-configuration.diff`: the code and configuration changes (diff of the changed files, plus the new `ResilienceExtensions.cs`).
2. `02-test-summary.txt`: every test with its result, and the totals (52 / 52 passed).
3. `03-retry-logs.txt`: the retry and circuit-breaker log lines from the resilience tests.

## Key concepts

- **Transient fault**: a short-lived failure (timeout, 503, connection reset) that is likely to succeed if tried again.
- **Exponential backoff**: wait longer before each retry (1 s, 2 s, 4 s) to give the remote service time to recover.
- **Jitter**: a random variation in each delay, so that many clients do not all retry at the same moment.
- **Circuit breaker**: after too many failures it "opens" and fails calls immediately for a break period. This protects the struggling service and your own threads. After the break it lets a test call through ("half-open").
- **Total versus per-attempt timeout**: the total timeout limits everything the caller waits for. The per-attempt timeout limits a single try.
- **Pipeline order**: in `AddResilienceHandler` the first strategy added is the outermost. The total timeout therefore wraps the retries, which wrap the circuit breaker, which wraps each attempt.

## Interview questions

**Q: Your API calls no external service. Where does Polly belong?**
A: The JWT bearer handler for Entra ID makes outbound calls: it downloads the tenant metadata and signing keys from `login.microsoftonline.com`. Giving it a resilient handler through `BackchannelHttpHandler` protects the only real dependency without inventing a new one.

**Q: Why put the 10 s timeout first in the pipeline?**
A: The first strategy is the outermost. Added first, the timeout caps the entire operation including all retries, which is what "total timeout" means. Added last, as in `AddRetry().AddCircuitBreaker().AddTimeout()`, it would limit each attempt instead, and the worst case would be about 4 × 10 s plus delays.

**Q: Why a 1 s base delay instead of Polly's 2 s default?**
A: With 2 s, the delays are about 2 + 4 + 8 = 14 s, more than the 10 s total, so the third retry would never happen. With 1 s, the delays total about 7 s and all three retries fit.

**Q: Why `MinimumThroughput = 4`?**
A: The circuit breaker only evaluates the failure ratio once that many calls are seen in the window. Polly's default of 100 would never be reached by a call that happens a few times a day. A value of 2 would open the circuit after the 2nd failure and stop the 3 retries early. 4 (1 + 3 retries) lets one fully failed call open the circuit without interrupting its own retries.

**Q: How do you know failures are not swallowed?**
A: The test with persistent failures asserts that the caller receives the final `503`, that 3 retry warnings and a circuit-opened error are logged, and that the next call throws `BrokenCircuitException`. In production, the JWT handler logs the failure and the request gets `401`.

**Q: Which errors are retried, and is retrying always safe?**
A: Network exceptions, timeouts, 408, 429 and 5xx. Retrying is safe only for idempotent requests. Here they are `GET`s. A non-idempotent `POST` could create duplicates.

**Q: How did the tests force transient failures without the internet?**
A: `ConfigurePrimaryHttpMessageHandler` replaced the `entra-id` client's innermost (network) handler with a scripted handler. The resilience handlers above it stayed real, so the tests exercise the actual pipeline.

**Q: What problem does `PooledConnectionLifetime` solve here?**
A: The JWT handler keeps one handler for the app's whole lifetime, so `IHttpClientFactory` never rotates it. Recycling pooled connections every 5 minutes still picks up DNS changes.
