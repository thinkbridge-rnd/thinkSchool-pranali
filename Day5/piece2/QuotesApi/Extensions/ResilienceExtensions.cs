using Microsoft.Extensions.Http.Resilience;
using Polly;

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
}
