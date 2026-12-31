# Day 21: HybridCache and Stampede Protection

`GET /api/quotes/{id}` reads through .NET HybridCache: an in-memory L1 cache, a Redis L2 cache, then the database. HybridCache's built-in stampede protection lets concurrent requests for the same uncached quote share one load.

## Results

| Measure (20 requests/sec, 100 quote IDs) |   Before |            After |
| ---------------------------------------- | -------: | ---------------: |
| SQL quote lookups per second             |      ~20 | ~1.68 (observed) |
| Median p50 latency                       |  8.21 ms |          4.07 ms |
| Median p99 latency                       | 53.36 ms |         40.33 ms |
| Cache hit rate                           |      n/a |           91.67% |

The p99 change is indicative only because individual runs overlap. See the [full report](evidence/results.md) for the methodology, evidence and limitations.

The measured 91.67% hit rate represents requests that did not execute the cache factory, including requests that joined an in-progress factory. It is not a strict L1-only hit rate.

## How it works

| Setting                        | Value                                      |
| ------------------------------ | ------------------------------------------ |
| Cache key                      | `quote:{id}`                               |
| L1 (per API instance)          | 30 seconds                                 |
| L2 (Redis), overall expiration | 60 seconds                                 |
| Invalidation                   | After a successful create or delete        |
| Metrics                        | `quotes.cache.hits`, `quotes.cache.misses` |

The code is in [QuoteCache.cs](QuotesApi/Caching/QuoteCache.cs).

HybridCache's built-in stampede protection coordinates concurrent requests within one API instance. It is not a distributed lock across multiple API instances.

## Run locally

You need the .NET 10 SDK and Docker.

1. Start Redis:

   ```powershell
   docker run -d --name day21-redis -p 6379:6379 redis:7.4
   ```

   If the container already exists, use:

   ```powershell
   docker start day21-redis
   ```

2. Set the user secrets once, as described in the [API README](QuotesApi/README.md#setup-one-time-in-development).

3. Start the API:

   ```powershell
   cd QuotesApi
   dotnet run --launch-profile http
   ```

The API listens at `http://localhost:5183` and uses SQLite. In Development it connects to Redis at `localhost:6379`. In other environments, set `ConnectionStrings__Redis`; without it, only the L1 cache is used.

Publishing and consuming quote events also need Azure Service Bus access; see the [API README](QuotesApi/README.md).

## Check the cache

Request an existing quote, then list the Redis keys within 60 seconds:

```powershell
Invoke-RestMethod http://localhost:5183/api/quotes/1
docker exec day21-redis redis-cli --scan --pattern "quote:*"
```

To watch the hit and miss counters, install `dotnet-counters` once and attach to the running API:

```powershell
dotnet tool install --global dotnet-counters
dotnet-counters monitor -n QuotesApi --counters QuotesApi
```

## Load test

The load test ran against SQL Server with a database named `Day21LoadDb` holding quotes with IDs 1 to 100. The seed script is not included here.

In the API terminal, from `QuotesApi`:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "LoadTest"
$env:ASPNETCORE_URLS = "http://localhost:5190"
$env:Database__Provider = "SqlServer"
$env:ConnectionStrings__DefaultConnection = "<SQL Server connection string for Day21LoadDb>"
$env:ConnectionStrings__Redis = "localhost:6379,abortConnect=false"
$env:Jwt__SigningKey = "<a random string of at least 32 characters>"
dotnet run --no-launch-profile -c Release
```

In a second terminal, from the repository root:

```powershell
docker run --rm -i -v "${PWD}:/scripts" grafana/k6 run -e BASE_URL=http://host.docker.internal:5190 -e RATE=20 -e DURATION=2m -e QUOTE_COUNT=100 /scripts/Day21/piece1/load-tests/quote-by-id.js
```

To start a run with an empty L2 cache, restart the API and delete the relevant quote keys from Redis. For example:

```powershell
docker exec day21-redis redis-cli DEL quote:1 quote:2
```

Avoid `FLUSHDB` unless you deliberately intend to delete every key in the selected Redis database.

## Tests

From `Day21/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

The current integration test suite has 99 passing tests and runs without Redis. There are no automated tests specifically for the caching behaviour yet.

## Layout

| Path                                 | Contents                           |
| ------------------------------------ | ---------------------------------- |
| [QuotesApi/](QuotesApi/)             | The API                            |
| [QuotesApi.Tests/](QuotesApi.Tests/) | Integration tests                  |
| [load-tests/](load-tests/)           | k6 script                          |
| [evidence/](evidence/)               | Report, screenshots and raw output |

![Cache hit rate under load](evidence/cache-hit-rate-under-load.png)
Database query count after caching
![SQL query count after caching](evidence/sql-cache-hit-rate-query-count.png)

Before vs after load test
![Baseline load test](evidence/baseline/baseline-run1-k6.png)

![After-cache load test](evidence/after-cache/after-cache-run1-k6.png)

Stampede protection
![Stampede protection SQL evidence](evidence/stampede-query-count-final.png)
