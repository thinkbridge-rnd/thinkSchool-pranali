using System.Net.Http.Headers;
using System.Text;
using Azure.Core;
using Azure.Identity;

// Sits between the Static Web App and the Quotes API.
// Reads carry a token from this app's managed identity. Login and writes pass the user's own
// request through unchanged. No client secret or key exists anywhere.
var builder = WebApplication.CreateBuilder(args);

string Required(string key) => builder.Configuration[key] is { Length: > 0 } value
    ? value
    : throw new InvalidOperationException($"Setting '{key}' is required.");

var apiBaseUrl = new Uri(Required("QuotesApi:BaseUrl"));
var tokenRequest = new TokenRequestContext([Required("QuotesApi:Scope")]);
// Azure.Identity keeps the token in memory only and renews it before it expires.
TokenCredential credential = new ManagedIdentityCredential(
    ManagedIdentityId.FromUserAssignedClientId(Required("ManagedIdentity:ClientId")));

builder.Services.AddHttpClient("api", client =>
{
    client.BaseAddress = apiBaseUrl;
    client.Timeout = TimeSpan.FromSeconds(40);
});
var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).WithMethods("GET", "POST").AllowAnyHeader()));

var app = builder.Build();
app.UseCors();

async Task<AuthenticationHeaderValue> ManagedIdentityHeader(CancellationToken cancellationToken) =>
    new("Bearer", (await credential.GetTokenAsync(tokenRequest, cancellationToken)).Token);

IResult Unavailable(Exception exception, string path)
{
    app.Logger.LogError(exception, "Could not reach the Quotes API for {Path}", path);
    return Results.Problem(title: "The Quotes API is not available.", statusCode: StatusCodes.Status502BadGateway);
}

static bool IsExpected(Exception exception) =>
    exception is AuthenticationFailedException or HttpRequestException or TaskCanceledException;

async Task<IResult> Send(HttpRequestMessage request, string tokenKind, CancellationToken cancellationToken)
{
    var clients = app.Services.GetRequiredService<IHttpClientFactory>();
    using var response = await clients.CreateClient("api").SendAsync(request, cancellationToken);
    var status = (int)response.StatusCode;
    // Only the kind of token is logged, never the token or the body.
    app.Logger.LogInformation("{Method} {Path} sent with {TokenKind}: {Status}",
        request.Method, request.RequestUri, tokenKind, status);
    var body = await response.Content.ReadAsStringAsync(cancellationToken);
    return body.Length == 0
        ? Results.StatusCode(status)
        : Results.Text(body, response.Content.Headers.ContentType?.ToString(), Encoding.UTF8, status);
}

// Reads: any Authorization header from the browser is replaced by the managed-identity token.
async Task<IResult> Read(string path, CancellationToken cancellationToken)
{
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = await ManagedIdentityHeader(cancellationToken);
        return await Send(request, "a managed-identity token", cancellationToken);
    }
    catch (Exception exception) when (IsExpected(exception))
    {
        return Unavailable(exception, path);
    }
}

// Login and writes: the managed-identity token is never added, so a visitor gains no rights here.
async Task<IResult> PassThrough(HttpContext context, string path)
{
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StreamContent(context.Request.Body)
        };
        if (context.Request.ContentType is { } contentType)
            request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.Length > 0)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        return await Send(request, "the caller's own credentials", context.RequestAborted);
    }
    catch (Exception exception) when (IsExpected(exception))
    {
        return Unavailable(exception, path);
    }
}

app.MapGet("/api/quotes", (HttpContext context, CancellationToken _) =>
    Read("/api/quotes" + context.Request.QueryString, context.RequestAborted));
app.MapGet("/api/quotes/{id:int}", (int id, HttpContext context) =>
    Read($"/api/quotes/{id}", context.RequestAborted));

app.MapPost("/api/quotes", (HttpContext context, CancellationToken _) => PassThrough(context, "/api/quotes"));
foreach (var action in new[] { "login", "refresh", "logout" })
    app.MapPost($"/api/auth/{action}", (HttpContext context, CancellationToken _) => PassThrough(context, $"/api/auth/{action}"));

// Proof that the API accepts the managed identity and its Quotes.Write role. An empty quote is
// posted: 401 = token rejected, 403 = role missing, 400 = authorized and nothing saved.
app.MapGet("/health/identity", async (HttpContext context, CancellationToken _) =>
{
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = await ManagedIdentityHeader(context.RequestAborted);
        var clients = context.RequestServices.GetRequiredService<IHttpClientFactory>();
        using var response = await clients.CreateClient("api").SendAsync(request, context.RequestAborted);
        app.Logger.LogInformation("Identity check returned {Status}", (int)response.StatusCode);
        return Results.Ok(new { apiStatus = (int)response.StatusCode });
    }
    catch (Exception exception) when (IsExpected(exception))
    {
        return Unavailable(exception, "/health/identity");
    }
});

app.Run();
