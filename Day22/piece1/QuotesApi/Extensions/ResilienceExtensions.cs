using System.Threading.RateLimiting;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Retry;
using Polly.Timeout;
using StackExchange.Redis;

namespace QuotesApi.Extensions;

public static class ResilienceExtensions
{
    // The JWT handler of the Entra scheme downloads the tenant's OpenID metadata and Microsoft's
    // signing keys from login.microsoftonline.com through this client. It is the API's only outgoing HTTP call.
    public const string EntraIdHttpClient = "entra-id";

    // Order matters: the first strategy added is the outermost.
    // Total timeout (10 s) -> retry (3, exponential + jitter) -> circuit breaker -> per-attempt timeout (2 s).
    public static IServiceCollection AddEntraIdHttpClient(this IServiceCollection services)
    {
        services.AddHttpClient(EntraIdHttpClient)
            // The JWT handler keeps this handler for the app's lifetime, so the factory never rotates it.
            // Recycling pooled connections keeps DNS changes visible anyway.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            })
            .AddResilienceHandler("default", (pipeline, context) =>
            {
                var logger = context.ServiceProvider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("QuotesApi.Resilience");

                // Base delay of the exponential backoff; tests shorten it so they do not wait seconds.
                var retryDelay = context.ServiceProvider
                    .GetRequiredService<IConfiguration>()
                    .GetValue("Resilience:EntraId:RetryBaseDelay", TimeSpan.FromSeconds(1));

                pipeline
                    .AddTimeout(new HttpTimeoutStrategyOptions
                    {
                        Name = "TotalTimeout",
                        Timeout = TimeSpan.FromSeconds(10),
                        OnTimeout = args =>
                        {
                            logger.LogError(
                                "Request to {Client} timed out after the total limit of {Timeout} s",
                                EntraIdHttpClient, args.Timeout.TotalSeconds);
                            return default;
                        }
                    })
                    .AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        // 1 s base: about 1 + 2 + 4 s of delays, so all 3 retries fit inside the 10 s total.
                        Delay = retryDelay,
                        OnRetry = args =>
                        {
                            logger.LogWarning(
                                "Retry {Retry} of {MaxRetries} for {Client} in {DelayMs} ms after {Reason}",
                                args.AttemptNumber + 1, 3, EntraIdHttpClient,
                                (long)args.RetryDelay.TotalMilliseconds,
                                args.Outcome.Exception?.GetType().Name
                                    ?? $"HTTP {(int?)args.Outcome.Result?.StatusCode}");
                            return default;
                        }
                    })
                    .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                    {
                        FailureRatio = 0.5,
                        SamplingDuration = TimeSpan.FromSeconds(30),
                        // Metadata downloads are rare. 4 = 1 attempt + 3 retries, so the circuit can open after
                        // one fully failed call, but never cuts that call's own retries short.
                        MinimumThroughput = 4,
                        OnOpened = args =>
                        {
                            logger.LogError(
                                "Circuit for {Client} opened for {BreakSeconds} s",
                                EntraIdHttpClient, args.BreakDuration.TotalSeconds);
                            return default;
                        },
                        OnHalfOpened = _ =>
                        {
                            logger.LogInformation("Circuit for {Client} is half-open; testing", EntraIdHttpClient);
                            return default;
                        },
                        OnClosed = _ =>
                        {
                            logger.LogInformation("Circuit for {Client} closed", EntraIdHttpClient);
                            return default;
                        }
                    })
                    .AddTimeout(new HttpTimeoutStrategyOptions
                    {
                        Name = "AttemptTimeout",
                        // Stops one hanging attempt from using the whole 10 s budget.
                        Timeout = TimeSpan.FromSeconds(2)
                    });
            });

        return services;
    }

    public const string RedisPipeline = "redis";
    public const string RedisGetOperation = "Get";

    // The pipeline around every asynchronous Redis call (see ResilientDistributedCache).
    // Order matters: the first strategy added is the outermost.
    //   bulkhead -> retry -> circuit breaker -> timeout
    public static IServiceCollection AddRedisResilience(this IServiceCollection services)
    {
        services.AddResiliencePipeline(RedisPipeline, (pipeline, context) =>
        {
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("QuotesApi.Resilience");

            // Tests register their own clock, to end a break without waiting 5 seconds.
            pipeline.TimeProvider =
                context.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;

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
        });

        return services;
    }

    // Failures of Redis itself, including our own timeout.
    private static bool IsRedisFailure(Exception? exception) =>
        exception is RedisConnectionException or RedisTimeoutException or TimeoutRejectedException;
}
