# Day 22: Resilience with Polly

Redis is the L2 cache behind `GET /api/quotes/{id}`. A Polly pipeline protects it with a bulkhead, retry with backoff, a circuit breaker and a timeout. When Redis fails, quotes are still served from the L1 cache or the database.

## Architecture

```text
GET /api/quotes/{id}
    |
QuoteCache
    |
HybridCache                  L1 in memory; on a miss asks L2
    |
ResilientDistributedCache    our IDistributedCache wrapper
    |
Polly:  bulkhead -> retry -> circuit breaker -> timeout
    |
RedisCache -> Redis
```

When the read from Redis fails or is rejected, HybridCache loads the quote from the database. The wrapper is registered only when `ConnectionStrings:Redis` is set. The Entra ID HTTP pipeline is unchanged.

| File | Contents |
| ---- | -------- |
| [ResilienceExtensions.cs](QuotesApi/Extensions/ResilienceExtensions.cs) | The pipeline (`AddRedisResilience`) |
| [ResilientDistributedCache.cs](QuotesApi/Caching/ResilientDistributedCache.cs) | The wrapper |
| [InfrastructureExtensions.cs](QuotesApi/Extensions/InfrastructureExtensions.cs) | Registration and Redis client settings |

## The pipeline

The first strategy added is the outermost.

```csharp
pipeline
    // 1. Bulkhead: at most 20 calls at a time, none queued.
    .AddRateLimiter(new RateLimiterStrategyOptions
    {
        DefaultRateLimiterOptions = new ConcurrencyLimiterOptions
        {
            PermitLimit = 20,
            QueueLimit = 0
        },
        OnRejected = _ =>
        {
            logger.LogWarning("Redis bulkhead is full; call rejected");
            return default;
        }
    })
    // 2. Retry: reads only, 2 retries after 100 ms and 200 ms.
    .AddRetry(new RetryStrategyOptions
    {
        MaxRetryAttempts = 2,
        BackoffType = DelayBackoffType.Exponential,
        Delay = TimeSpan.FromMilliseconds(100),
        UseJitter = false,
        // Set, Remove and Refresh are never retried: a late repeat could undo a
        // newer change.
        ShouldHandle = args => ValueTask.FromResult(
            args.Context.OperationKey == RedisGetOperation &&
            IsRedisFailure(args.Outcome.Exception)),
        OnRetry = args =>
        {
            logger.LogWarning(
                "Redis retry {Retry} in {DelayMs} ms after {Reason}",
                args.AttemptNumber + 1,
                (long)args.RetryDelay.TotalMilliseconds,
                args.Outcome.Exception?.GetType().Name);
            return default;
        }
    })
    // 3. Circuit breaker: when half of at least 4 attempts in 10 s fail, stop
    // calling Redis for 5 s, then let one trial call through.
    .AddCircuitBreaker(new CircuitBreakerStrategyOptions
    {
        FailureRatio = 0.5,
        MinimumThroughput = 4,
        SamplingDuration = TimeSpan.FromSeconds(10),
        BreakDuration = TimeSpan.FromSeconds(5),
        ShouldHandle = args => ValueTask.FromResult(IsRedisFailure(args.Outcome.Exception)),
        OnOpened = args =>
        {
            logger.LogError(
                "Redis circuit opened after {Reason}",
                args.Outcome.Exception?.GetType().Name);
            return default;
        },
        OnHalfOpened = _ =>
        {
            logger.LogInformation("Redis circuit is half-open; testing");
            return default;
        },
        OnClosed = _ =>
        {
            logger.LogInformation("Redis circuit closed");
            return default;
        }
    })
    // 4. Timeout: each attempt may wait 1 s.
    .AddTimeout(new TimeoutStrategyOptions
    {
        Timeout = TimeSpan.FromSeconds(1),
        OnTimeout = args =>
        {
            logger.LogWarning(
                "Redis {Operation} timed out after 1 s", args.Context.OperationKey);
            return default;
        }
    });
```

```csharp
// Failures of Redis itself, including our own timeout.
private static bool IsRedisFailure(Exception? exception) =>
    exception is RedisConnectionException or RedisTimeoutException or TimeoutRejectedException;
```

### Why this order

1. **Bulkhead** is outermost, so one cache call takes one permit, retries included. A rejected call never reaches the retry or the breaker.
2. **Retry** is outside the breaker, so the breaker counts every attempt. When the circuit is open, the retry does not repeat the rejection.
3. **Circuit breaker** is outside the timeout, so a timed-out attempt counts as a failure.
4. **Timeout** is innermost, so each attempt gets its own 1 second.

## The strategies

**Retry with exponential backoff.** A failed read is tried again after 100 ms, then 200 ms. Only `GetAsync` is retried: reading twice changes nothing. A delayed `SetAsync` or `RemoveAsync` could undo a newer change, and `RefreshAsync` would extend an expiry again.

**Circuit breaker.** It has three states:

```text
Closed --(failures)--> Open --(5 s, then the next call)--> Half-Open --(success)--> Closed
                         ^                                     |
                         +-------------(Redis failure)---------+
```

- **Closed:** calls go to Redis.
- **Open:** calls are rejected at once with `BrokenCircuitException`.
- **Half-Open:** one trial call goes to Redis. It closes or reopens the circuit.

**Timeout.** The caller waits at most 1 second per attempt. The Redis client can ignore cancellation, so the wrapper stops waiting with `WaitAsync`. The operation may still finish later; the wrapper observes its exception.

**Bulkhead.** At most 20 cache calls run at once, with no queue. The 21st is rejected immediately, so a slow Redis cannot tie up an unlimited number of requests.

The Redis client also has 1 s connect and command timeouts, 1 connect retry and `BacklogPolicy.FailFast` (do not queue commands while disconnected).

## Test results

From `Day22/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

Last run: build succeeded with 0 warnings and 0 errors; **114 tests passed, 0 failed** (99 existing, 15 for resilience). The tests need no Redis server.

| What is proven | Tests |
| -------------- | ----- |
| Retry and backoff | `Get_FailsOnce_IsRetriedAndSucceeds`, `Get_KeepsFailing_BacksOffExponentially` |
| Changes are not retried | `ChangingOperation_Fails_IsNotRetried` (3 cases) |
| Circuit opens and rejects | `SustainedFailure_OpensCircuit_AndRejectsCalls`, `RepeatedTimeouts_OpenCircuit` |
| Half-open | `AfterBreak_SuccessfulProbe_ClosesCircuit`, `AfterBreak_FailedProbe_ReopensCircuit` |
| Timeout | `HangingOperation_TimesOut_WithoutBeingStopped` |
| Bulkhead | `Bulkhead_Full_RejectsTheNextCall_UntilOthersFinish` |
| Fallback, L1, one load per quote | [CacheResilienceTests.cs](QuotesApi.Tests/CacheResilienceTests.cs) (4 tests) |

The pipeline tests are in [RedisResilienceTests.cs](QuotesApi.Tests/RedisResilienceTests.cs).

## Live demonstration

You need the .NET 10 SDK, Docker, and the user secrets from the [API README](QuotesApi/README.md#setup-one-time-in-development).

1. Start Redis. Port 6379 must be free, so stop any other Redis container first.

   ```powershell
   docker run -d --name day22-redis -p 6379:6379 redis:7
   ```

2. In terminal A, from `Day22/piece1/QuotesApi`, start the API and keep a copy of the log:

   ```powershell
   dotnet run --launch-profile http | Tee-Object "$env:TEMP\day22.log"
   ```

3. In terminal B, define a helper. Each call asks for 5 quote IDs. Use new IDs every time, because a quote in L1 never reaches Redis. "Not found" (404) is fine.

   ```powershell
   function Read-Quotes($from) {
       $from..($from + 4) | ForEach-Object {
           curl.exe -s -o NUL -w "%{http_code} %{time_total}s`n" "http://localhost:5183/api/quotes/$_"
       }
   }
   ```

4. Run these one line at a time, watching terminal A:

   | Command in terminal B | Expected in terminal A |
   | --------------------- | ---------------------- |
   | `Read-Quotes 1000` | No resilience lines (Redis is healthy) |
   | `docker stop day22-redis` | Wait about 10 s, so healthy calls leave the sampling window |
   | `Read-Quotes 2000` | Retry lines, then `circuit opened` |
   | `Read-Quotes 3000` (at once) | `rejected: the circuit is open` |
   | `docker start day22-redis` | Wait at least 5 s |
   | `Read-Quotes 4000` | `half-open`, then `circuit closed` |

5. Show only the resilience lines:

   ```powershell
   Select-String -Path "$env:TEMP\day22.log" -Pattern "QuotesApi.Resilience|ResilientDistributedCache"
   ```

If Redis has not reconnected when the trial call runs, the circuit opens again. Wait 5 seconds and use new IDs.

To see the timeout instead of a connection error, repeat with `docker pause day22-redis` and `docker unpause day22-redis`.

## Captured logs

### Open

Messages observed during the live outage (excerpts, without timestamps):

```text
Polly.CircuitBreaker.BrokenCircuitException: The circuit is now open and is not allowing calls.
StackExchange.Redis.RedisConnectionException: No connection is active/available to service this operation.
QuotesApi.Caching.ResilientDistributedCache: Redis Get rejected: the circuit is open
```

Redis was stopped, so calls failed with `RedisConnectionException`. With the circuit open, Polly rejected further calls with `BrokenCircuitException` without contacting Redis. These excerpts show the circuit while it was already open; the message logged at the moment it opened is not among them.

### Recovery

```text
16:49:15 WRN Polly: Resilience event occurred. EventName: 'OnCircuitHalfOpened', Source: 'redis/(null)/CircuitBreaker', Operation Key: 'Get', Result: 'null'
16:49:15 INF QuotesApi.Resilience: Redis circuit is half-open; testing
16:49:15 INF QuotesApi.Resilience: Redis circuit closed
```

Redis was restarted after the outage. Once the 5-second break had passed, Polly let one half-open trial request through. That Redis request succeeded, so Polly closed the circuit and normal cache operations could resume.

## Limitations

- **The bulkhead limits waiting calls, not every Redis operation.** After a timeout the permit is released while the operation may still be running. The client's 1 s timeout is what ends it.
- While the circuit is open, cache removals are lost, so Redis can serve an old value for up to 60 seconds after it recovers.
- A trial call that ends in something other than a Redis failure (a cancelled request, or another error) closes the circuit, because Polly treats an unhandled outcome as a success. If Redis is still down, the next failures open it again.
- A read that overlaps a delete can still put the old value back in the cache (this was so before Day 22).
- The breaker and bulkhead are per app instance.

## Caching background

Cache key `quote:{id}`, L1 for 30 seconds, L2 for 60 seconds, removed after a create or delete. The code is in [QuoteCache.cs](QuotesApi/Caching/QuoteCache.cs), unchanged from Day 21. The Day 21 load test script is in [load-tests/](load-tests/).
