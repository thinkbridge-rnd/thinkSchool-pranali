using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

// A request the API cannot read is the client's mistake: 400, never 500.
[Collection(SqlServerCollection.Name)]
public class BadRequestTests
{
    private readonly SqlServerFixture _sql;

    public BadRequestTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task Login_MalformedJson_Returns400ProblemDetails()
    {
        await using var factory = new QuotesApiFactory(_sql);
        await using var app = AsInDevelopment(factory);
        var client = app.CreateClient();
        var body = new StringContent("{ not json", Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/api/auth/login", body);

        await ShouldBeBadRequestAsync(response);
    }

    [Fact]
    public async Task GetQuotes_MissingPage_Returns400ProblemDetails()
    {
        await using var factory = new QuotesApiFactory(_sql);
        await using var app = AsInDevelopment(factory);
        var client = app.CreateClient();

        var response = await client.GetAsync("/api/quotes?size=10");

        await ShouldBeBadRequestAsync(response);
    }

    // In Development, ASP.NET Core throws on a request it cannot bind instead of answering 400
    // itself. Turning that on here reproduces it, without loading the developer's user-secrets.
    private static WebApplicationFactory<Program> AsInDevelopment(QuotesApiFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true)));

    private static async Task ShouldBeBadRequestAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().Should().Be("The request is invalid.");
    }
}
