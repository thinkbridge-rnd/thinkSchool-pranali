# Day 2, Piece 3: Test the Domain Layer

## Objective

The `Collection` aggregate owns its rules: a valid name, a positive owner, at
most 50 distinct quotes, and no removing a quote that is not there. This piece
tests those rules directly, in a separate test project, without starting the
API or using a database. Each test creates a `Collection`, calls one method,
and checks the result or the exception.

This piece builds on [Day 2 Piece 2](../piece2/README.md). The API itself, its
endpoints and its dependency injection are described in the
[API README](QuotesApi/README.md).

## Why the domain tests are separate

|                 | `Tests.Domain`                                  | `QuotesApi.Tests`                                        |
| --------------- | ----------------------------------------------- | -------------------------------------------------------- |
| Tests           | The `Collection` rules                          | Endpoints, service, repository, middleware, cancellation |
| Needs           | Domain classes (Collection and CollectionItem). | A web host, an in-memory SQLite database or fakes        |
| A failure means | A business rule is broken                       | Wiring, HTTP or data access is broken                    |

A domain test has no HTTP request, no `DbContext`, no fixture and no mock. That
keeps it small and fast, and when it fails the cause is the rule itself, not
the infrastructure around it.

## Collection rules

| Rule                                                    | What happens when it is broken                                                   |
| ------------------------------------------------------- | -------------------------------------------------------------------------------- |
| The name is required (empty or spaces only is rejected) | `ArgumentException`: "Collection name is required."                              |
| The name has 3 to 80 characters after trimming          | `ArgumentException`: "Collection name must contain between 3 and 80 characters." |
| The owner ID is positive                                | `ArgumentException` with `ParamName` `ownerId`: "Owner ID must be positive."     |
| A quote can be in a collection only once                | `InvalidOperationException`: "The quote is already in this collection."          |
| A collection holds at most 50 quotes                    | `InvalidOperationException`: "A collection cannot contain more than 50 items."   |
| Only a quote in the collection can be removed           | `KeyNotFoundException`: "The quote is not in this collection."                   |
| Two items with the same values are equal                | `CollectionItem` is a record, so it compares by value                            |

The name rules pass `nameof(name)` to the exception, so .NET adds
"(Parameter 'name')" to the message. The tests use `*` wildcards, so they
check the meaningful part of the message only.

## Rules and their tests

All tests are in [`Tests.Domain/CollectionTests.cs`](Tests.Domain/CollectionTests.cs).

| Rule                         | Test                                     | Cases                                  | Checks                                                                               |
| ---------------------------- | ---------------------------------------- | -------------------------------------- | ------------------------------------------------------------------------------------ |
| Name required                | `EmptyNameThrows`                        | `""`, `"  "`                           | `ArgumentException`, message `*required*`                                            |
| Name length                  | `NameWithWrongLengthThrows`              | 2 and 81 characters                    | `ArgumentException`, message `*between 3 and 80*`                                    |
| Name length (valid boundary) | `NameWithBoundaryLengthIsAccepted`       | 3 and 80 characters                    | The collection keeps the name                                                        |
| Positive owner               | `OwnerIdThatIsNotPositiveThrows`         | 0, -1                                  | `ArgumentException`, message `*Owner ID must be positive*`, `ParamName` is `ownerId` |
| 50-item limit                | `AddingThe51stItemThrowsAndKeeps50Items` | 51st distinct quote                    | `InvalidOperationException`, message `*more than 50*`, still 50 items                |
| No duplicates                | `AddingDuplicateQuoteThrows`             | Same quote twice                       | `InvalidOperationException`, message `*already in this collection*`                  |
| Remove only existing         | `RemovingMissingQuoteThrows`             | Empty collection                       | `KeyNotFoundException`, message `*not in this collection*`                           |
| Add then remove              | `AddingThenRemovingLeavesNoItems`        | One quote                              | No items left                                                                        |
| Value equality               | `ItemsWithTheSameValuesAreEqual`         | Same quote and time in two collections | Equal, but not the same object                                                       |

xUnit counts each `InlineData` case as one test, so the file has 13 tests.

### Name boundaries

Testing only invalid names would not catch a rule that is off by one, for
example `Length <= 3` instead of `Length < 3`. So both sides of each limit are
tested: 2 and 81 characters fail, 3 and 80 characters pass.

### Owner ID

The owner ID currently comes from the request body, so the aggregate rejects 0
and negative values. The test also checks `ParamName`, because
`CollectionService` uses it to return a field error for `ownerId` rather than
for `name`.

### The 50-item limit

The test adds 50 distinct quotes, then tries a 51st. Besides the exception, it
checks the collection still has exactly 50 items: a rejected operation must not
leave the aggregate partly changed.

### Duplicate and missing items

Adding a quote that is already in the collection is rejected, and removing a
quote that is not in it is rejected. Adding and then removing the same quote
leaves the collection empty.

### Record value equality

`CollectionItem` is a `record`, so two items with the same `QuoteId` and
`AddedAt` are equal even though they are different objects. The test checks
both: `Should().Be(...)` for equal values, and `Should().NotBeSameAs(...)` to
show they are not one shared object.

## Mentor feedback

| Feedback                                          | How it was addressed                                                                                                                                     |
| ------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Assert meaningful exception messages              | Every failure test uses `.WithMessage(...)`, so a test fails if the wrong rule throws, not just any exception of that type                               |
| Separate different rules into focused tests       | The old theory mixed "required" (`""`, `"  "`) and "too short" (`"ab"`); they are now `EmptyNameThrows` and `NameWithWrongLengthThrows`                  |
| Test valid boundaries, not only invalid values    | `NameWithBoundaryLengthIsAccepted` checks names of exactly 3 and 80 characters                                                                           |
| Check the state after a rejected operation        | The 51st-item test also checks the count is still 50                                                                                                     |
| Keep domain tests independent of API and database | The two pure domain tests (owner ID and item equality) moved from `QuotesApi.Tests` into `Tests.Domain`; neither project has a copy of the other's tests |

## Builds on Piece 2

Piece 3 carries forward the accepted Piece 2 implementation, including the
earlier review fixes and cancellation work. The following features are included:

- 400 for malformed JSON or a missing query value, a total count in the quote
  list, and no unused validation attributes.
- `GET /api/collections/{id}`, 201 Created with a `Location` header,
  `CollectionItem` as a record, and the positive owner ID rule.
- `IClock`, the service lifetimes, cancellation tokens down to EF Core, and
  `Add` instead of `AddAsync` in the collection repository.
- The `QuotesApi.Tests` project, without the two tests that moved into
  `Tests.Domain`.

## Run the tests

From this directory:

```powershell
cd Tests.Domain
dotnet test

cd ..\QuotesApi.Tests
dotnet test
```

Running `dotnet test` in this directory without a project name would run both
projects together, so the timing below comes from `Tests.Domain` alone.

## Timing evidence

Target: the domain tests run in under 50 ms when warm.

Commands, run from `Day2\piece3\Tests.Domain`:

```powershell
dotnet test --logger "console;verbosity=normal"
dotnet test --no-build
dotnet test --no-build
dotnet test --no-build
dotnet test --no-build
dotnet test --no-build
```

### Results

All runs: 13 total, 13 passed, 0 failed, 0 skipped.

| Run             | Command                                           | Overall test-run duration                       |
| --------------- | ------------------------------------------------- | ----------------------------------------------- |
| First (verbose) | `dotnet test --logger "console;verbosity=normal"` | 5.6 seconds (xUnit-level total: 4.5726 seconds) |
| Warm 1          | `dotnet test --no-build`                          | 1.8 seconds                                     |
| Warm 2          | `dotnet test --no-build`                          | 1.3 seconds                                     |
| Warm 3          | `dotnet test --no-build`                          | 1.0 second                                      |
| Warm 4          | `dotnet test --no-build`                          | 1.1 seconds                                     |
| Warm 5          | `dotnet test --no-build`                          | 4.2 seconds                                     |

All durations above are in **seconds**, not milliseconds.

### Individual test timings (first verbose run)

These are the times spent running each test, as reported per test by the
verbose run. They are separate from the overall test-run durations above.

| Test                                     | Duration |
| ---------------------------------------- | -------: |
| `AddingDuplicateQuoteThrows`             |    59 ms |
| `NameWithBoundaryLengthIsAccepted(80)`   |     2 ms |
| `NameWithBoundaryLengthIsAccepted(3)`    |   < 1 ms |
| `NameWithWrongLengthThrows(81)`          |     3 ms |
| `NameWithWrongLengthThrows(2)`           |     1 ms |
| `EmptyNameThrows("")`                    |     1 ms |
| `EmptyNameThrows("  ")`                  |     1 ms |
| `ItemsWithTheSameValuesAreEqual`         |     5 ms |
| `AddingThenRemovingLeavesNoItems`        |     7 ms |
| `RemovingMissingQuoteThrows`             |     1 ms |
| `AddingThe51stItemThrowsAndKeeps50Items` |    13 ms |
| `OwnerIdThatIsNotPositiveThrows(0)`      |     2 ms |
| `OwnerIdThatIsNotPositiveThrows(-1)`     |   < 1 ms |

One test, `AddingDuplicateQuoteThrows`, took 59 ms; the other 12 each took
less than 50 ms.

### What these numbers mean

- The overall duration is not the time spent inside the tests. It also
  includes starting the test host process, loading the test assembly,
  discovering the tests and reporting results.
- The warm runs ranged from **1.0 to 4.2 seconds**. The overall run therefore
  does **not** meet the under-50-ms target, and this README does not claim it
  does.
- The verbose run also lists the time spent inside each test, for example
  `Passed ... [< 1 ms]`. That per-test time is separate from the overall
  duration and should not be confused with it.
- Times varied between runs: warm 5 took 4.2 seconds, against 1.0 to 1.8
  seconds for the others. These runs do not show the cause.
