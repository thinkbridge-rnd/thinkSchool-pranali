# Day 3 exercise: xUnit with FluentAssertions

## What was built

- Test project `Quotes.Tests.Unit` with xUnit, FluentAssertions 7.x, and NSubstitute.
- One test class per production class:
  - `QuoteTests` for `Quote.Create`
  - `LoginValidatorTests` for `LoginValidator`
  - `CollectionValidatorTests` for `CollectionValidator`
  - `AuthServiceTests` for refresh and reuse detection in `AuthService`
  - `TokenServiceTests` for `TokenService`, using a fake clock
  - `CollectionServiceTests` for `CollectionService`, using a fake clock
- `FakeClock` in `Support/` is a test `IClock` that returns a time the test sets.
- Naming follows `Method_StateUnderTest_ExpectedBehavior`.
- Every test follows Arrange, Act, Assert. There are no `SetUp` methods.
- Parameterized cases use `[Theory]` with `[InlineData]`.

## Three sample tests

### 1. Validation branch with a parameterized case (`Quote.Create`)

```csharp
[Theory]
[InlineData(null)]
[InlineData("")]
[InlineData(" ")]
[InlineData("a")]
public void Create_AuthorBlankOrTooShort_ReturnsAuthorError(string? author)
{
    // Arrange
    var text = "Valid text";

    // Act
    var result = Quote.Create(author, text);

    // Assert
    result.IsSuccess.Should().BeFalse();
    result.Errors.Should().ContainSingle()
        .Which.Field.Should().Be("author");
}
```

### 2. Refresh-token reuse detection (`AuthService`)

```csharp
[Fact]
public async Task RefreshAsync_ReusedReplacedToken_RevokesWholeFamilyAndReturnsNull()
{
    // Arrange
    var users = Substitute.For<IUserRepository>();
    var refreshTokens = Substitute.For<IRefreshTokenRepository>();
    var tokens = Substitute.For<ITokenService>();
    var familyId = Guid.NewGuid();
    var replaced = new RefreshToken
    {
        UserId = 1,
        FamilyId = familyId,
        CreatedAt = Now.AddMinutes(-10),
        ExpiresAt = Now.AddDays(7),
        RevokedAt = Now.AddMinutes(-5),
        ReplacedByToken = "hash-of-newer-token"
    };
    refreshTokens.GetByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
        .Returns(Task.FromResult<RefreshToken?>(replaced));
    var service = CreateService(users, refreshTokens, tokens);

    // Act
    var result = await service.RefreshAsync("replaced-token", CancellationToken.None);

    // Assert
    result.Should().BeNull();
    await refreshTokens.Received(1).RevokeFamilyAsync(
        familyId, Now, Arg.Any<CancellationToken>());
}
```

### 3. Fake clock controls the recorded time (`CollectionService`)

```csharp
[Fact]
public async Task AddItemAsync_ValidQuote_RecordsFakeClockTimeAsAddedAt()
{
    // Arrange
    var now = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    var clock = new FakeClock(now);
    var collections = Substitute.For<ICollectionRepository>();
    var quotes = Substitute.For<IQuoteRepository>();
    var collection = new Collection("Favourites", 7);
    collections.GetByIdAsync(1, Arg.Any<CancellationToken>())
        .Returns(Task.FromResult<Collection?>(collection));
    quotes.GetByIdAsync(5, Arg.Any<CancellationToken>())
        .Returns(Task.FromResult<Quote?>(new Quote { Id = 5, Author = "Bob", Text = "Hello" }));
    var service = new CollectionService(
        collections, quotes, clock, NullLogger<CollectionService>.Instance);

    // Act
    var result = await service.AddItemAsync(1, 5, CancellationToken.None);

    // Assert
    result.Collection.Should().NotBeNull();
    result.Collection!.Items.Single().AddedAt.Should().Be(now);
}
```

## Test run output

Command: `dotnet test Quotes.Tests.Unit/Quotes.Tests.Unit.csproj`

```
Test Run Successful.
Total tests: 34
     Passed: 34
 Total time: 2.3467 Seconds
```

Wall-clock time for the whole `dotnet test` command, including the build: about 7.6 seconds.

The existing integration tests in `QuotesApi.Tests` also still pass: 8 of 8.
