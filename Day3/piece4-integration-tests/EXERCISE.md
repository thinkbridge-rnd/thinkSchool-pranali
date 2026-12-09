# Day 3 exercise: integration tests with WebApplicationFactory

## What was built

- Test project `Quotes.Tests.Integration` using `Microsoft.AspNetCore.Mvc.Testing`, xUnit, and FluentAssertions 7.x.
- `QuotesApiFactory` starts the real API in memory through `WebApplicationFactory<Program>`.
  - The database is an in-memory SQLite database. The connection stays open for the life of the factory, so the migrated tables remain available to the test.
  - `IClock` is replaced with `FakeClock`, which the test controls.
  - Routing, authentication, JWT validation, authorization policies, validation, and EF Core migrations are all the real code.
- Isolation: each test creates its own `QuotesApiFactory`, so it gets its own database, its own clock, and its own `HttpClient`. No test shares state with another.
- 13 integration tests in total.

## Two sample tests

### 1. Happy path: create a quote as an authorized user

```csharp
[Fact]
public async Task PostQuote_ValidRequest_Returns201AndSetsOwner()
{
    // Arrange
    await using var factory = new QuotesApiFactory();
    var client = factory.CreateClient();
    client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));

    // Act
    var response = await client.PostAsJsonAsync("/api/quotes", ValidQuote);

    // Assert
    response.StatusCode.Should().Be(HttpStatusCode.Created);
    var body = await response.Content.ReadFromJsonAsync<JsonElement>();
    body.GetProperty("createdByUserId").GetString().Should().Be("1");
}
```

### 2. Error path: validation returns ProblemDetails

```csharp
[Fact]
public async Task PostQuote_AuthorTooShort_Returns400ProblemDetails()
{
    // Arrange
    await using var factory = new QuotesApiFactory();
    var client = factory.CreateClient();
    client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", TestTokens.Create("1", "quotes.write"));
    var tooShort = new { author = "a", text = "Hello there" };

    // Act
    var response = await client.PostAsJsonAsync("/api/quotes", tooShort);

    // Assert
    response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
}
```

## What the 13 tests cover

| Area | Tests |
| --- | --- |
| Quotes: list, get by ID | Valid page returns 200; page 0 returns 400 ProblemDetails; missing quote returns 404 |
| Quotes: create | No token returns 401; token without write scope returns 403; valid request returns 201 and sets the owner; author too short returns 400 ProblemDetails |
| Quotes: delete | Not the owner returns 403; owner returns 204 |
| Auth | Wrong password returns 401; expired refresh token returns 401 after the fake clock moves forward 8 days |
| Collections | Create with a valid owner returns 200 |
| Startup | All EF Core migrations are applied |

## What the fake clock proves

The refresh-token test moves the fake clock 8 days forward. The refresh then returns 401. This only happens if the app reads the fake clock, not the real time, so the test also proves the clock replacement works.

Limit: JWT expiry is checked against real system time, not `IClock`, so the fake clock can't expire an access token during a request.

## Not covered (trimmed to 13 tests)

- Logout
- Adding an item to a collection
- Removing an item from a collection
- Successful login
- Reusing a refresh token
- A dedicated isolation test

These are good candidates for later work.

## Test run output

Command: `dotnet test` in `Quotes.Tests.Integration`

```
Test Run Successful.
Total tests: 13
     Passed: 13
 Total time: 6.8802 Seconds
```

Wall-clock time for the whole `dotnet test` command, including the build: about 11.6 seconds.
