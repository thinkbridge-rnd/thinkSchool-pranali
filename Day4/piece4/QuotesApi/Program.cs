using Microsoft.AspNetCore.Authorization;
using QuotesApi.Authorization;
using QuotesApi.Extensions;
using QuotesApi.Middleware;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuotesApi.Services;
using QuotesApi.Telemetry;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Replaces the default logging providers with Serilog. Every ILogger<T> now writes through it.
// No global Log.Logger: each host (including every test host) gets its own logger.
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

// Tracing: a span per request, its EF Core queries, outgoing HTTP calls, and our own "QuotesApi" spans.
builder.Services.AddSingleton<QuotesApiTelemetry>();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(QuotesApiTelemetry.SourceName))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(QuotesApiTelemetry.SourceName)
            .AddAspNetCoreInstrumentation()
            .AddEntityFrameworkCoreInstrumentation()
            .AddHttpClientInstrumentation();

        // The collector address comes from configuration (OpenTelemetry:Otlp:Endpoint).
        // When it is empty, nothing is exported over OTLP, so the app never waits on a missing collector.
        var otlpEndpoint = builder.Configuration["OpenTelemetry:Otlp:Endpoint"];
        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(otlpEndpoint));
        }

        // Optional extra output for local debugging; it does not replace the OTLP exporter.
        if (builder.Configuration.GetValue<bool>("OpenTelemetry:ConsoleExporter"))
        {
            tracing.AddConsoleExporter();
        }
    });

builder.Services.AddInfrastructure(builder.Configuration);

// Policies hold the rules in one place; endpoints only name the policy they need.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.CanEditQuotes, policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(TokenService.ScopeClaimType, Policies.QuotesWriteScope));

    options.AddPolicy(Policies.CanDeleteOwnQuote, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new QuoteOwnerRequirement()));
});
builder.Services.AddScoped<IAuthorizationHandler, QuoteOwnerHandler>();

var app = builder.Build();

// First, so every later log line of the request (including errors) carries the TraceId.
app.UseMiddleware<TraceIdLogContextMiddleware>();
app.UseMiddleware<ExceptionMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);
await app.SeedUserAsync(app.Lifetime.ApplicationStopping);

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();

public partial class Program { }