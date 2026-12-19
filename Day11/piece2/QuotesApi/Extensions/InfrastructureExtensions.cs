using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Data;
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

        EnsureAllowedSqlServerDatabase(db, app.Configuration);

        await db.Database.MigrateAsync(cancellationToken);
    }

    // Day 11 shares its SQL Server with other databases (Day 8, Day 9). Before anything is
    // written, check that the connection string names the one database this project may use.
    private static void EnsureAllowedSqlServerDatabase(QuotesDbContext db, IConfiguration configuration)
    {
        if (!db.Database.IsSqlServer())
            return;

        var requiredName = configuration["Database:RequiredName"];
        if (string.IsNullOrWhiteSpace(requiredName))
        {
            throw new InvalidOperationException(
                "Database:RequiredName must be set when Database:Provider is SqlServer.");
        }

        // Only parses the text: no connection is opened. An empty Database= is rejected too,
        // because SQL Server would otherwise use the login's default database (master for sa).
        // The message never contains the connection string, so the password cannot leak.
        var actualName = new SqlConnectionStringBuilder(
            db.Database.GetConnectionString() ?? string.Empty).InitialCatalog;

        if (!string.Equals(actualName, requiredName, StringComparison.OrdinalIgnoreCase))
        {
            var shownName = string.IsNullOrWhiteSpace(actualName) ? "(none)" : actualName;
            throw new InvalidOperationException(
                $"Refusing to apply migrations: the SQL Server connection string targets database " +
                $"'{shownName}', but this project may only use '{requiredName}'. " +
                "Check ConnectionStrings:DefaultConnection in the Day 11 user-secrets.");
        }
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