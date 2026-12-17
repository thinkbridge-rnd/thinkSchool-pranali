using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseMiddleware<ExceptionMiddleware>();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();

public partial class Program { }