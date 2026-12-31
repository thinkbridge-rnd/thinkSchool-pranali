using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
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

// Optional Azure Key Vault: when KeyVault:Uri is set, its secrets become configuration values.
// DefaultAzureCredential uses the App Service managed identity in Azure and your
// "az login" / Visual Studio sign-in locally. A secret named "ApplicationInsights--ConnectionString"
// becomes the setting "ApplicationInsights:ConnectionString".
var keyVaultUri = builder.Configuration["KeyVault:Uri"];
if (!string.IsNullOrWhiteSpace(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(new Uri(keyVaultUri), new DefaultAzureCredential());
}

// Application Insights is switched on only when a connection string is available, from the
// standard APPLICATIONINSIGHTS_CONNECTION_STRING setting or from Key Vault. Nothing is hard-coded.
var appInsightsConnectionString = FirstNonEmpty(
    builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"],
    builder.Configuration["ApplicationInsights:ConnectionString"]);
var azureMonitorEnabled = appInsightsConnectionString is not null;

if (azureMonitorEnabled)
{
    // Serilog forwards every event to the registered logger providers, so the OpenTelemetry
    // logger added by UseAzureMonitor receives them. The default providers (Console, Debug,
    // EventSource) are removed first, so the console does not show each line twice.
    builder.Logging.ClearProviders();
}

// Replaces the default logging providers with Serilog. Every ILogger<T> now writes through it.
// No global Log.Logger: each host (including every test host) gets its own logger.
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext(),
    writeToProviders: azureMonitorEnabled);

// Tracing: a span per request, its EF Core queries, outgoing HTTP calls, and our own "QuotesApi" spans.
builder.Services.AddSingleton<QuotesApiTelemetry>();
var openTelemetry = builder.Services.AddOpenTelemetry();

if (azureMonitorEnabled)
{
    // Azure Monitor distro: exports traces, metrics and logs to Application Insights.
    // It adds ASP.NET Core and HttpClient instrumentation itself; the calls below use the same
    // packages, so the instrumentation is shared, not doubled.
    openTelemetry.UseAzureMonitor(options => options.ConnectionString = appInsightsConnectionString);
}

openTelemetry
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
    })
    .WithMetrics(metrics =>
    {
        metrics.AddMeter(QuotesApiTelemetry.SourceName);
    });

builder.Services.AddInfrastructure(builder.Configuration);

// Policies hold the rules in one place; endpoints only name the policy they need.
builder.Services.AddAuthorization(options =>
{
    // User tokens (InternalJwt, or Entra user tokens) carry "scope"; Managed Identity tokens carry
    // the application role in "roles". The role value is configurable, with a default.
    var serviceWriteRole = builder.Configuration["EntraId:ServiceWriteRole"] ?? "Quotes.Write";

    options.AddPolicy(Policies.CanEditQuotes, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            context.User.HasClaim(TokenService.ScopeClaimType, Policies.QuotesWriteScope) ||
            context.User.HasClaim(claim =>
                (claim.Type == "roles" || claim.Type == System.Security.Claims.ClaimTypes.Role) &&
                claim.Value == serviceWriteRole)));

    options.AddPolicy(Policies.CanDeleteOwnQuote, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new QuoteOwnerRequirement()));
});
builder.Services.AddScoped<IAuthorizationHandler, QuoteOwnerHandler>();


builder.Services.AddHealthChecks();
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
app.MapHealthChecks("/health");

app.Run();

public partial class Program
{
    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}