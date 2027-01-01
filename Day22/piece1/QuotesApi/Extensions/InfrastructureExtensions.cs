using System.Text;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Polly.Registry;
using StackExchange.Redis;
using QuotesApi.BackgroundJobs;
using QuotesApi.Caching;
using QuotesApi.Data;
using QuotesApi.Messaging;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;
using BCryptNet = BCrypt.Net.BCrypt;

namespace QuotesApi.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        // Database:Provider picks the database. SQLite is the default; the integration tests use SqlServer.
        var provider = configuration["Database:Provider"] ?? "Sqlite";

        if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            // The repositories ask for QuotesDbContext, so they receive the SQL Server subclass.
            services.AddDbContext<QuotesDbContext, SqlServerQuotesDbContext>(options =>
                options.UseSqlServer(connectionString));
        }
        else if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            services.AddDbContext<QuotesDbContext>(options =>
                options.UseSqlite(connectionString));
        }
        else
        {
            throw new InvalidOperationException(
                $"Unknown Database:Provider '{provider}'. Use 'Sqlite' or 'SqlServer'.");
        }

        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddTransient<ICollectionService, CollectionService>();
        services.AddSingleton<IClock, SystemClock>();

        // Timeout, retry, circuit breaker and bulkhead for Redis.
        services.AddRedisResilience();

        // L2: Redis, only when a connection string is configured. HybridCache picks it up by itself.
        var redisConnectionString = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            services.AddSingleton<IDistributedCache>(provider =>
            {
                var redis = ConfigurationOptions.Parse(redisConnectionString);
                // The client's own limits end the operations our timeout stopped waiting for.
                redis.ConnectTimeout = 1000;
                redis.AsyncTimeout = 1000;
                redis.SyncTimeout = 1000;
                redis.ConnectRetry = 1;
                // Fail at once while disconnected, instead of queuing commands to send later.
                redis.BacklogPolicy = BacklogPolicy.FailFast;

                return new ResilientDistributedCache(
                    new RedisCache(Options.Create(new RedisCacheOptions { ConfigurationOptions = redis })),
                    provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
                    provider.GetRequiredService<ILogger<ResilientDistributedCache>>());
            });
        }

        // L1: in-memory, built into HybridCache.
        services.AddHybridCache();
        // Holds no DbContext or repository: it creates a scope for each load.
        services.AddSingleton<QuoteCache>();

        // Quote events go to a Service Bus topic. DefaultAzureCredential uses your "az login"
        // locally and the managed identity in Azure, so there is no connection string.
        services.AddOptions<ServiceBusOptions>()
            .Bind(configuration.GetSection(ServiceBusOptions.SectionName))
            .Validate(
                s => !string.IsNullOrWhiteSpace(s.FullyQualifiedNamespace) &&
                     !string.IsNullOrWhiteSpace(s.TopicName),
                "ServiceBus:FullyQualifiedNamespace and ServiceBus:TopicName are required.")
            .ValidateOnStart();
        services.AddSingleton(provider => new ServiceBusClient(
            provider.GetRequiredService<IOptions<ServiceBusOptions>>().Value.FullyQualifiedNamespace,
            new DefaultAzureCredential()));
        services.AddSingleton<IQuoteEventPublisher, ServiceBusQuoteEventPublisher>();

        // Publishes what the outbox holds. The relay is scoped, like the DbContext it uses, and
        // the worker runs it in the background. Run only one instance: see OutboxRelay.
        services.AddScoped<OutboxRelay>();
        services.AddHostedService<OutboxRelayWorker>();

        // One handler per subscription, scoped like the DbContext they use, and one worker
        // that receives that subscription's messages and calls it.
        services.AddSingleton<IQuoteNotificationSender, LoggingQuoteNotificationSender>();
        services.AddScoped<NotificationHandler>();
        services.AddScoped<AuditHandler>();
        services.AddHostedService<NotificationSubscriptionWorker>();
        services.AddHostedService<AuditSubscriptionWorker>();

        // Binds the "Jwt" section (appsettings.json, appsettings.{Environment}.json, user-secrets,
        // environment variables; later sources win) to JwtOptions.
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        // Checks the bound values once at startup, so a missing secret stops the app immediately.
        services.AddOptions<JwtOptions>()
            .Validate(
                s => Encoding.UTF8.GetByteCount(s.SigningKey) >= 32,
                "Jwt:SigningKey must be at least 32 bytes (256 bits).")
            .Validate(
                s => !string.IsNullOrWhiteSpace(s.Issuer) &&
                     !string.IsNullOrWhiteSpace(s.Audience),
                "Jwt:Issuer and Jwt:Audience are required.")
            .Validate(
                s => s.AccessTokenLifetime > TimeSpan.Zero && s.RefreshTokenLifetime > TimeSpan.Zero,
                "Jwt:AccessTokenLifetime and Jwt:RefreshTokenLifetime must be positive.")
            .ValidateOnStart();
        services.AddSingleton<ITokenService, TokenService>();

        services.AddOptions<EntraIdSettings>()
            .Bind(configuration.GetSection(EntraIdSettings.SectionName))
            .Validate(
                s => Guid.TryParse(s.TenantId, out _),
                "EntraId:TenantId must be a GUID.")
            .Validate(
                s => !string.IsNullOrWhiteSpace(s.Audience),
                "EntraId:Audience is required.")
            .ValidateOnStart();

        services.AddAuthentication(AuthSchemes.Dynamic)
            .AddPolicyScheme(AuthSchemes.Dynamic, AuthSchemes.Dynamic, options =>
                options.ForwardDefaultSelector = AuthSchemes.SelectScheme)
            .AddJwtBearer(AuthSchemes.Internal, _ => { })
            .AddJwtBearer(AuthSchemes.Entra, _ => { });
        services.AddOptions<JwtBearerOptions>(AuthSchemes.Internal)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                var settings = jwt.Value;

                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Issuer,
                    ValidateAudience = true,
                    ValidAudience = settings.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(settings.SigningKey)),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    // No grace period: an expired token is rejected right away.
                    ClockSkew = TimeSpan.Zero
                };
            });
        services.AddEntraIdHttpClient();
        services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
            .Configure<IOptions<EntraIdSettings>, IHttpMessageHandlerFactory>((bearer, entra, handlers) =>
            {
                var settings = entra.Value;

                // Metadata and signing-key downloads go through the resilient "entra-id" pipeline.
                // The JWT handler still builds its own HttpClient (user agent, 1-minute client timeout, 10 MB limit).
                bearer.BackchannelHttpHandler = handlers.CreateHandler(ResilienceExtensions.EntraIdHttpClient);

                // Microsoft's public signing keys are downloaded from the authority on the first Entra token.
                bearer.Authority = settings.Authority;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    // The issuer comes from the tenant's metadata, so only this tenant's tokens pass.
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    // v2 tokens carry the client ID as the audience; v1 tokens carry the api:// URI.
                    ValidAudiences = [settings.Audience, settings.ClientId],
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ValidateLifetime = true
                };
            });
        return services;
    }

    public static async Task ApplyMigrationsAsync(
        this WebApplication app, CancellationToken cancellationToken)
    {
        using var scope = app.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync(cancellationToken);
    }

    // Creates the first user from Seed:Email / Seed:Password when both are configured.
    // Seed:Scopes (default "quotes.write") sets what that user may do; an empty value gives no permissions.
    public static async Task SeedUserAsync(
        this WebApplication app, CancellationToken cancellationToken)
    {
        var email = app.Configuration["Seed:Email"];
        var password = app.Configuration["Seed:Password"];
        var scopes = app.Configuration["Seed:Scopes"] ?? "quotes.write";

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            return;

        using var scope = app.Services.CreateScope();

        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var normalizedEmail = User.NormalizeEmail(email);

        if (await users.GetByEmailAsync(normalizedEmail, cancellationToken) is not null)
            return;

        await users.AddAsync(new User
        {
            Email = normalizedEmail,
            PasswordHash = BCryptNet.HashPassword(password),
            Scopes = scopes.Trim()
        }, cancellationToken);
    }
}