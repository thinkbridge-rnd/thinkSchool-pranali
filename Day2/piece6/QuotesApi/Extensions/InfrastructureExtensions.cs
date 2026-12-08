using System.Text;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddDbContext<QuotesDbContext>(options =>
            options.UseSqlite(connectionString));

        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();
        services.AddTransient<ICollectionService, CollectionService>();
        services.AddSingleton<IClock, SystemClock>();

        services.AddOptions<JwtSettings>()
            .Bind(configuration.GetSection(JwtSettings.SectionName))
            .Validate(
                s => Encoding.UTF8.GetByteCount(s.Key) >= 32,
                "Jwt:Key must be at least 32 bytes (256 bits).")
            .ValidateOnStart();
        services.AddSingleton<ITokenService, TokenService>();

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
}