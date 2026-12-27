# Day 4 – Piece 1: CI with GitHub Actions

## Result

Successful run:
https://github.com/thinkbridge-rnd/thinkSchool-pranali/actions/runs/48496729243

| Check | Result |
|---|---|
| Integration tests | 18 passed, 0 failed |
| Line coverage | 81.76% (771 of 943 lines) |
| Minimum required | 70% |
| Migration classes in the coverage report | 0 |
| Artifacts | `test-results` (TRX) and `coverage-report` (Cobertura) both uploaded |

## 1. What GitHub Actions and CI are

**Continuous Integration (CI)** means every change is built and tested automatically
as soon as it is pushed. Problems show up within minutes instead of after the code is
merged.

**GitHub Actions** is GitHub's built-in CI service. A workflow is a YAML file in
`.github/workflows/`. GitHub reads it, starts a fresh virtual machine (a *runner*),
and runs the steps listed in the file.

Our workflow is [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml). It has
one job, named **Build and test**, which runs on `ubuntu-latest`.

## 2. When the workflow runs

```yaml
on:
  push:
  pull_request:
    branches: [main]
```

- `push:` with no filter means a push to **any branch** starts the workflow.
- `pull_request` with `branches: [main]` means it also runs for every pull request
  whose **target is `main`**.

Other settings at the top of the file:

```yaml
permissions:
  contents: read

env:
  TEST_PROJECT: Day4/piece1/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
  COVERAGE_SETTINGS: Day4/piece1/coverlet.runsettings
  COVERAGE_MIN: 70
```

- `permissions: contents: read` gives the workflow read-only access to the repository.
  It only needs to read the code, so that is all it gets.
- `env` defines values used by several steps: the test project path, the coverage
  settings file and the minimum coverage. Changing the minimum means editing one line.
- There is no solution (`.sln`) file. The workflow points at the test project, and
  `dotnet` builds the API project too, because the test project references it.
- `timeout-minutes: 25` stops the job if something hangs.

## 3. Set up .NET 10, restore, build and test

| Step | What it does |
|---|---|
| `actions/checkout@v4` | Downloads the repository code onto the runner. |
| `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x` | Installs the latest .NET 10 SDK. |
| `dotnet restore "$TEST_PROJECT"` | Downloads the NuGet packages for the test project and the API project. |
| `dotnet build "$TEST_PROJECT" --no-restore` | Compiles both projects. `--no-restore` skips restoring again because the previous step already did it. |
| `dotnet test ... --no-build ...` | Runs the tests on the code that was just built. `--no-build` skips compiling again. |

The full test command:

```bash
dotnet test "$TEST_PROJECT" --no-build \
  --settings "$COVERAGE_SETTINGS" \
  --logger "trx;LogFileName=test-results.trx" \
  --collect:"XPlat Code Coverage"
```

- `--settings` loads `coverlet.runsettings` (see section 5).
- `--logger "trx;LogFileName=test-results.trx"` writes the results to a TRX file
  (an XML test-results format that Visual Studio and Azure DevOps can open).
- `--collect:"XPlat Code Coverage"` turns on the `coverlet.collector` package, which
  records which lines the tests ran.

**If any test fails, `dotnet test` exits with an error, so the step and the whole job
fail.** No extra setting is needed for that.

You can run the same commands locally from the repository root:

```powershell
dotnet restore Day4/piece1/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
dotnet build Day4/piece1/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj --no-restore
dotnet test Day4/piece1/Quotes.Tests.Integration/Quotes.Tests.Integration.csproj --no-build --settings Day4/piece1/coverlet.runsettings --logger "trx;LogFileName=test-results.trx" --collect:"XPlat Code Coverage"
```

Docker must be running locally, because the tests start SQL Server in a container.

## 4. SQL Server integration tests with Testcontainers

The tests run against a **real SQL Server**, not an in-memory database.

- `Support/SqlServerFixture.cs` uses the `Testcontainers.MsSql` package (4.17.0) to
  start `mcr.microsoft.com/mssql/server:2022-latest` in Docker once for the whole
  test run, and stops it at the end.
- `Support/SqlServerCollection.cs` is an xUnit collection, so all test classes share
  that one container.
- `Support/QuotesApiFactory.cs` starts the API in memory with `WebApplicationFactory`.
  It points the API at SQL Server and gives **each test its own database**, so tests
  cannot affect each other.
- `ubuntu-latest` runners already have Docker installed, so the workflow needs no
  extra service setup. The first step that touches SQL Server pulls the image.

The 18 tests:

| File | Tests |
|---|---|
| `QuotesEndpointTests.cs` | 9 tests: paging, 400 for a bad page, 404, 401 without a token, 403 without the write scope, 201 create, 400 validation, 403 delete by non-owner, 204 delete by owner |
| `AuthEndpointTests.cs` | 5 tests: wrong password, expired refresh token (using `FakeClock`), valid refresh, refresh-token reuse revoking the whole token family, logout |
| `CollectionEndpointTests.cs` | 3 tests: create a collection, add a quote, remove a quote |
| `StartupTests.cs` | 1 test: all migrations are applied at startup |

Five of these were added in Day 4 to raise coverage with meaningful checks:
`Refresh_ValidToken_ReturnsNewTokenPair`, `Refresh_ReusedToken_RevokesWholeFamily`,
`Logout_ValidToken_Returns204AndRevokesToken`, `AddItem_ExistingQuote_Returns200WithItem`
and `RemoveItem_ItemInCollection_Returns204AndItemIsGone`. A small helper,
`Support/TestApi.cs`, logs in and creates quotes for these tests.

## 5. Cobertura coverage and the migration exclusion

`coverlet.collector` writes a report named `coverage.cobertura.xml`. Cobertura is a
common XML coverage format. Its root element has two numbers we use:
`lines-valid` (lines that could run) and `lines-covered` (lines the tests ran).

[`coverlet.runsettings`](coverlet.runsettings):

```xml
<DataCollector friendlyName="XPlat Code Coverage">
  <Configuration>
    <Format>cobertura</Format>
    <ExcludeByFile>**/Migrations/*.cs,**/Migrations/**/*.cs</ExcludeByFile>
  </Configuration>
</DataCollector>
```

EF Core migrations are **generated code**. They are large and are not logic we
wrote, so counting them would make the coverage number misleading.
`ExcludeByFile` removes every `.cs` file under any `Migrations` folder from the report.
The coverage gate prints how many migration classes are still in the report; the
green run shows **0**.

## 6. The 70% minimum coverage gate

`coverlet.collector` **measures** coverage but cannot **enforce** a minimum (that
option exists only in other coverlet tools). So the workflow has its own step,
**Coverage gate (minimum 70%)**, written in PowerShell (`shell: pwsh`). It:

1. Finds every `coverage.cobertura.xml` file under the repository. It fails if there is none.
2. Compares the files by SHA-256 hash. The TRX logger keeps a second, identical copy of
   the report, which is fine. Two **different** reports would be ambiguous, so the step fails.
3. Reads the XML and the `lines-valid` and `lines-covered` values. It fails if the file
   is not valid XML, the values are missing, or `lines-valid` is 0.
4. Calculates `100 × lines-covered ÷ lines-valid`, rounded to 2 decimals.
5. Prints the report path, the number of migration classes, and the result.
6. Fails the job if the result is below `COVERAGE_MIN` (70).

Each failure prints a `::error::` line, which GitHub shows as a red annotation on the
run summary. The green run printed:

```text
Classes from Migrations files (should be 0): 0
Line coverage: 771 of 943 lines = 81.76% (minimum 70%)
Coverage gate passed.
```

## 7. Uploading the artifacts

An **artifact** is a file the workflow saves so you can download it from the run page
after the runner is deleted.

| Artifact | Files |
|---|---|
| `test-results` | `**/TestResults/*.trx` |
| `coverage-report` | `**/TestResults/**/coverage.cobertura.xml` |

Both upload steps use:

- `actions/upload-artifact@v4`
- `if: always()`, so results are uploaded **even when tests or the coverage gate fail**.
  That is when you need them most.
- `if-no-files-found: warn`, so a missing file gives a warning instead of hiding the
  real error from an earlier step.
- `overwrite: true`, so re-running the job replaces the artifact instead of failing.

In the green run, both artifacts were uploaded. They are listed at the bottom of the
run summary page.

## 8. Branch protection on `main`

A branch protection rule stops anyone from merging into `main` unless the **Build and
test** check is green. It needs admin rights on the repository.

1. Open the repository on GitHub → **Settings** → **Branches**
   (or **Rules → Rulesets** for the newer page).
2. Add a rule for the branch name pattern `main`.
3. Turn on **Require status checks to pass before merging**.
4. Search for **Build and test** and select it.
5. Optionally turn on **Require branches to be up to date before merging**.
6. Save the rule.

Notes:

- The check name is the job's `name:` value (`Build and test`), not the workflow name.
- GitHub only lists a check after it has run at least once, so the workflow had to run
  before this step.
- `ci.yml` has no path filters, so the check is reported on every pull request. A
  required check that never runs would block every merge.

## What I learned

- A workflow is just a list of the same commands I run locally, on a fresh machine.
- `--no-restore` and `--no-build` avoid repeating work and prove the earlier steps
  produced what the next step needs.
- Coverage tools often measure without enforcing, so a gate has to be added on purpose.
- Generated code such as migrations should be excluded so the number reflects real code.
- `if: always()` on upload steps keeps the evidence when something fails.
- A required status check turns CI from a report into a rule.

## Update: security fixes carried forward from Day 3 Piece 5

The results above describe the original submission. Later, the fixes made in
`Day3/piece5-testcontainers` were copied into this piece:

- Collection endpoints need a signed-in user, writing needs write access, and only the
  owner can change a collection. The owner comes from the token, not the request body.
- Refresh token rotation is atomic, and logout revokes the whole token family.
- Microsoft Entra tokens with `access_as_user` can write. A token with no usable issuer gets 401.
- Malformed requests get 400 instead of 500, and duplicate items are also detected on SQL Server.
- New `GET /api/collections/{id}`. Creating a collection now returns 201.
- EF Core packages were updated and `Microsoft.Bcl.Cryptography` added, which clears the
  vulnerable package warnings.

The `MakeCollectionOwnerIdString` migration changes `OwnerId` from a number to text.
Collections created before it keep their old number as the owner, so no user can change them.

`CreateCollection_ValidOwner_Returns200` was replaced, because creating a collection now
needs sign-in and returns 201. The other original tests are still here.

| Check (run locally) | Before | After |
|---|---|---|
| Integration tests | 18 passed | 65 passed |
| Line coverage (Migrations excluded) | 81.76% | 90.38% |

The `Build and test` check in CI currently runs `Day4/piece4`, not this piece, so these
numbers come from a local run.
