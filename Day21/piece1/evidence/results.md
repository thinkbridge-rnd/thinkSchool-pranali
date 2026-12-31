# Day 21: HybridCache and Stampede Protection

## Summary

`GET /api/quotes/{id}` now reads through .NET HybridCache, with an in-memory L1 and a Redis L2.

| Measure (20 requests/sec, 100 quote IDs) | Before | After |
| --- | ---: | ---: |
| SQL quote lookups per second | ~20 | ~1.68 (observed) |
| p50 latency (median of 3 runs) | 8.21 ms | 4.07 ms |
| p95 latency (median of 3 runs) | 13.69 ms | 12.42 ms |
| p99 latency (median of 3 runs) | 53.36 ms | 40.33 ms |
| Cache hit rate | n/a | 91.67% |

The clearest gains are database load and p50 latency. The p99 improvement is not conclusive, because the per-run ranges before and after overlap (section 5).

## 1. Objective and implementation

Reduce database load on a frequently read endpoint, prevent many concurrent misses from all reaching the database, and measure the effect.

| Part | Location |
| --- | --- |
| Read-through cache and invalidation | [QuoteCache.cs](../QuotesApi/Caching/QuoteCache.cs) |
| HybridCache and Redis registration | [InfrastructureExtensions.cs](../QuotesApi/Extensions/InfrastructureExtensions.cs) |
| Endpoint integration | [QuoteEndpointExtensions.cs](../QuotesApi/Extensions/QuoteEndpointExtensions.cs) |
| Hit and miss counters | [QuotesApiTelemetry.cs](../QuotesApi/Telemetry/QuotesApiTelemetry.cs), exported in [Program.cs](../QuotesApi/Program.cs) |
| Load-test script | [quote-by-id.js](../load-tests/quote-by-id.js) |

## 2. Cache architecture

```text
GET /api/quotes/{id}
  -> L1 (in-memory, per API instance, 30 s)
  -> L2 (Redis, 60 s)
  -> SQL Server
```

- **Key:** `quote:{id}`.
- **Expiration:** `LocalCacheExpiration` is 30 seconds (L1). `Expiration` is 60 seconds (overall, including L2).
- **Redis:** registered only when `ConnectionStrings:Redis` is set. Without it, the API runs with L1 only. The string is in `appsettings.Development.json`; other environments must supply it, for example as `ConnectionStrings__Redis`.
- **Stampede protection:** provided by HybridCache. Concurrent requests for the same uncached key share one factory execution. No custom or distributed locks were added, so the protection applies within one API instance.
- **Database access:** the factory creates its own DI scope, because a shared load can outlive the request that started it.
- **Invalidation:** the key is removed after a successful create or delete. Removing on create clears a previously cached "not found" result for that ID. A failed removal is logged and does not fail the request, so a stale entry can remain until it expires.

## 3. Cache hit rate

Custom counters `quotes.cache.hits` and `quotes.cache.misses`, read with `dotnet-counters`.

| Counter | Start | End | Measured |
| --- | ---: | ---: | ---: |
| Hits | 5 | 2,206 | 2,201 |
| Misses | 1 | 201 | 200 |
| Requests | | | 2,401 |

**Hit rate: 2,201 / 2,401 = 91.67%**

**What the counters mean:**

- A **miss** is a request whose cache factory ran, so it queried the database.
- A **hit** is a request that did not run the factory. This includes L1 hits, L2 (Redis) hits and requests that joined a factory already in progress. A "hit" therefore does not always mean the value was already cached.

200 misses is consistent with 100 keys each being loaded about twice in a 2-minute run with a 60-second expiry. The hit rate depends on this workload: more distinct IDs or a lower request rate would reduce it.

The end values are shown in [cache-hit-rate-under-load.png](cache-hit-rate-under-load.png). The starting values were noted at the time of the run; no screenshot of them is in this folder.

## 4. Stampede protection

**Test:** 20 concurrent requests for the same uncached quote.

| Query Store execution count (query ID 85) | Value |
| --- | ---: |
| Before | 10,977 |
| After | 10,978 |
| **Additional SQL executions** | **1** |

[Redis MONITOR output](stampede-redis-monitor.txt) for `quote:99` shows:

1. One L2 lookup (`HMGET`), which found no entry.
2. One write of the quote (`HMSET`), followed by `EXPIRE 60`.
3. A read from Redis about 30 seconds later without another write, consistent with L1 having expired while the L2 entry was still valid.

**Limit of this evidence:** the folder holds the query counts and the Redis trace, but no script or client log of the 20 requests. The concurrency level is recorded here from the test run and cannot be checked from the files.

## 5. Latency and throughput, before and after

Both sets use the same k6 script: `constant-arrival-rate`, 20 requests/sec, 2 minutes, random IDs from 1 to 100.

| Run | p50 before / after (ms) | p95 before / after (ms) | p99 before / after (ms) |
| --- | --- | --- | --- |
| 1 | 8.21 / 4.29 | 13.69 / 15.37 | 53.36 / 63.90 |
| 2 | 8.40 / 4.00 | 12.82 / 11.70 | 37.59 / 35.90 |
| 3 | 8.00 / 4.07 | 14.00 / 12.42 | 58.78 / 40.33 |
| **Median** | **8.21 / 4.07** | **13.69 / 12.42** | **53.36 / 40.33** |
| Change in median | -50% | -9% | -24% |

- **Throughput:** about 20 requests/sec in all six runs. The load generator fixes this rate, so it does not show maximum capacity.
- **Errors:** 0% HTTP failures and 100% of checks passed in all six runs.
- **Tail latency:** after-cache run 1 had a higher p95 and p99 than baseline run 1. With three runs per side and overlapping ranges, the p99 change should be read as indicative only.

## 6. Database load

| Measurement | Requests | SQL executions | Per second |
| --- | ---: | ---: | ---: |
| Baseline, 3 runs (3,768 to 10,969) | 7,201 | 7,201 | ~20 |
| After cache, latest run (11,580 to 11,781) | 2,401 | 201 | ~1.68 |

**Observed reduction: about 91.6%.**

Query Store counts are **cumulative**, and an interval may include activity unrelated to the load test. The same query is also used by other code paths, such as delete and notification handling. This is an **observed reduction, not a perfectly isolated benchmark**. The 201 executions differ by one from the 200 measured misses; the cause was not investigated. The per-second figure assumes the nominal 120-second run duration.

A wider interval agrees: the count rose from 10,978 (after the stampede test) to 11,580 (after the three after-cache latency runs), which is 602 executions, or about 200 per run. This carries the same caveat.

## 7. Methodology and limitations

**Setup:** .NET 10, SQL Server 2022 (`Day21LoadDb`, 100 quotes), API on port 5190, k6 in Docker, Redis 7.4.12 in Docker. Background workers were left enabled during the baseline. Database load was measured with SQL Server Query Store, and cache behaviour with `dotnet-counters` and Redis `MONITOR`.

**Limitations:**

- One machine hosted the whole test setup, so latency includes local contention.
- The after-cache evidence does not record the build configuration, whether the cache was warm or cold at the start of each run, or the Redis state for each run.
- No k6 output was saved for the hit-rate run; its 2,401 requests match the sum of the counter changes.
- At 20 requests/sec over 100 IDs, the load test rarely overlaps requests for one key, so it does not test stampede protection. Section 4 is the only stampede evidence.
- Stampede protection was not tested across multiple API instances.
- There are no automated tests for caching, and no test run after the caching changes is recorded here.
- Invalidation on create and delete, and behaviour during a Redis outage, were not tested.

## 8. Evidence index

### This folder

| File | Shows |
| --- | --- |
| [cache-metrics.png](cache-metrics.png) | Early counter check: 2 hits, 1 miss |
| [cache-hit-rate-under-load.png](cache-hit-rate-under-load.png) | Counters after the hit-rate run: 2,206 hits, 201 misses |
| [sql-cache-hit-rate-query-count.png](sql-cache-hit-rate-query-count.png) | Query Store count after the hit-rate run: 11,781 |
| [pre-test-count.png](pre-test-count.png) | Count before the stampede test: 10,977 |
| [stamped-query-count.png](stamped-query-count.png) | Count of 10,977 (result grid only) |
| [stampede-query-count-final.png](stampede-query-count-final.png) | Count after the stampede test: 10,978 |
| [stampede-redis-monitor.txt](stampede-redis-monitor.txt) | Redis commands for `quote:99` |

### baseline/

| File | Shows |
| --- | --- |
| [results.md](baseline/results.md) | Baseline report |
| [baseline-run1-k6.png](baseline/baseline-run1-k6.png) | Run 1 k6 summary |
| [baseline-run2-k6.png](baseline/baseline-run2-k6.png) | Run 2 k6 summary |
| [baseline-run3-k6.png](baseline/baseline-run3-k6.png) | Run 3 k6 summary |
| [sql-query-id-85.png](baseline/sql-query-id-85.png) | Count before the baseline: 3,768 |
| [sql-final-execution.png](baseline/sql-final-execution.png) | Count after the baseline: 10,969 |

### after-cache/

| File | Shows |
| --- | --- |
| [run1-k6.txt](after-cache/run1-k6.txt) | Run 1 full k6 output |
| [run2-k6.txt](after-cache/run2-k6.txt) | Run 2 full k6 output |
| [run3-k6.txt](after-cache/run3-k6.txt) | Run 3 full k6 output |
| [after-cache-run1-k6.png](after-cache/after-cache-run1-k6.png) | Run 1 k6 summary |
| [after-cache-run2-k6.png](after-cache/after-cache-run2-k6.png) | Run 2 k6 summary |
| [after-cache-run3-k6.png](after-cache/after-cache-run3-k6.png) | Run 3 k6 summary |
| [sql-final-execution.png](after-cache/sql-final-execution.png) | Count after the after-cache runs: 11,580 |
