using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Register the database, repositories and services.
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

// First in the pipeline, so it catches errors from every endpoint.
app.UseMiddleware<ExceptionMiddleware>();

// Create or update the database tables.
await app.ApplyMigrationsAsync();

app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();
