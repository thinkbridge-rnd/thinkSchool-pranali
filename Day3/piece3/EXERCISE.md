# Day 3 exercise: xUnit with FluentAssertions

## What was built

- Test project `Quotes.Tests.Unit` with xUnit, FluentAssertions 7.x, and NSubstitute.
- One test class per production class:
  - `QuoteTests` for `Quote.Create`
  - `LoginValidatorTests` for `LoginValidator`
  - `CollectionValidatorTests` for `CollectionValidator` (`ValidateAddItem`)
  - `AuthServiceTests` for refresh, reuse detection and logout in `AuthService`
  - `TokenServiceTests` for `TokenService`, using a fake clock
  - `CollectionServiceTests` for `CollectionService`, using a fake clock
- `FakeClock` in `Support/` is a test `IClock` that returns a time the test sets.
- Naming follows `Method_StateUnderTest_ExpectedBehavior`.
- Every test follows Arrange, Act, Assert. There are no `SetUp` methods.
- Parameterized cases use `[Theory]` with `[InlineData]`.

## Three sample tests

These samples are copied from the current test files.

### 1. Validation branch with a parameterized case (`Quote.Create`)

```csharp
[Theory]
[InlineData(null)]
[InlineData("")]
[InlineData(" ")]
public void Create_AuthorBlank_ReturnsAuthorError(string? author)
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

The author rule is 1 to 200 characters after trimming, so a one-letter author is
valid. See "Quote rules" below.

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
        .Returns(Task.FromResult<Quote?>(Quote.Create("Bob", "Hello").Quote!));
    var service = new CollectionService(
        collections, quotes, clock, NullLogger<CollectionService>.Instance);

    // Act
    var result = await service.AddItemAsync(1, 5, CancellationToken.None);

    // Assert
    result.Collection.Should().NotBeNull();
    result.Collection!.Items.Single().AddedAt.Should().Be(now);
}
```

## Quote rules

These are the rules the code enforces now (`Quote.MaxAuthorLength` = 200,
`Quote.MaxTextLength` = 1000). Values are trimmed before the check.

| Field | Rule |
| --- | --- |
| `author` | 1 to 200 characters |
| `text` | 1 to 1000 characters |

## Test run output

Unit tests. Command: `dotnet test Quotes.Tests.Unit/Quotes.Tests.Unit.csproj`

```
Passed!  - Failed:     0, Passed:    33, Skipped:     0, Total:    33, Duration: 1 s - Quotes.Tests.Unit.dll (net10.0)
```

Integration tests in `QuotesApi.Tests`. Command: `dotnet test QuotesApi.Tests/QuotesApi.Tests.csproj`

```
Passed!  - Failed:     0, Passed:    67, Skipped:     0, Total:    67, Duration: 31 s - QuotesApi.Tests.dll (net10.0)
```

The 67 integration tests include:
- 52 from the earlier pieces;
- 10 collection authorization tests (`CollectionAuthorizationTests.cs`): 401 without a token, 403 without `quotes.write`, 403 for a non-owner, and 200/201/204 for the owner;
- 5 null/missing-issuer tests (`NullIssuerTests.cs`), described under "Changes in this piece".

Total for both projects: **100 of 100 passed** (67 integration + 33 unit).

Both projects build with 0 errors and 0 warnings (checked with a clean rebuild).

## Changes in this piece

- Collection create, add item and remove item now require `quotes.write`.
- The collection owner comes from the token. The `ownerId` field is removed from
  the create request, and `CollectionValidator.ValidateCreate` is removed with it.
- Add and remove item return 403 for anyone who does not own the collection.
- Entra tokens are mapped from `scp` to `scope`; `access_as_user` alone cannot write.
- A token with a missing or null `iss` claim goes to `InternalJwt` and is rejected
  with 401, not 500. `NullIssuerTests` checks this through `POST /api/quotes` and
  checks `AuthSchemes.SelectScheme` directly. The guard is needed for an explicit
  `"iss": null`; without it that case returns 500 (verified by removing the guard
  in a scratch copy).
- Entra behaviour is tested with a test-only stand-in for Microsoft's signature
  check, not with a live Microsoft-issued token.
- Refresh rotation, reuse detection, logout, soft delete and paging come from the
  Day 3 piece 2 baseline.

## Assignment check

The assignment brief for this piece was not available as a file in the
workspace, so the requirements in this section are the ones listed in the change
request, not a checked copy of the brief. Confirm them against the brief before
submitting.
