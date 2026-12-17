# Day 10 – Piece 1: EF Core Change Tracker + AsNoTracking

## Objective

1. Demonstrate EF Core **identity resolution**.
2. Show when entities are **tracked** and when they are **not tracked**.
3. Measure the read performance of **tracking vs `AsNoTracking()`** on 10,000 rows (time and memory).
4. Explain when **not** to use `AsNoTracking()`.

The measured numbers are in [Results.md](Results.md).

## Setup

- **Project:** `Day10/QuotesPerformance`, a .NET 10 console app.
- **Packages:** `Microsoft.EntityFrameworkCore.Sqlite` 10.0.16 and `BenchmarkDotNet` 0.15.8.
- **Database:** SQLite file `Day10/QuotesPerformance/quotes.db`. It is created and seeded by the app and ignored by Git.
- **Data:** 10,000 `Quote` rows. All values come from formulas, not `Random`, so every run and every machine gets the same data.
- **Code:** everything is in one file, `Program.cs`: the entity, the `DbContext`, the seeder, the demos and the benchmark.

## How to run

Run these from `Day10/QuotesPerformance`, always in Release mode:

```powershell
dotnet run -c Release              # change tracker demos (also seeds the database on first run)
dotnet run -c Release -- bench     # BenchmarkDotNet: tracking vs AsNoTracking
```

To reset the data, delete `quotes.db` and run again.

## Files

| File | What it does |
| --- | --- |
| `QuotesPerformance/Program.cs` | `Quote` entity, `QuotesContext`, deterministic `Seeder`, 4 demos, `TrackingBenchmarks` class |
| `QuotesPerformance/QuotesPerformance.csproj` | .NET 10 console project with the two packages |
| `Day10/.gitignore` | Excludes `bin/`, `obj/`, `*.db` and `BenchmarkDotNet.Artifacts/` |

## The two query variants

Both read all 10,000 quotes. The only difference is `AsNoTracking()`.

```csharp
// Variant 1: normal tracking (the EF Core default)
[Benchmark(Baseline = true)]
public List<Quote> WithTracking()
{
    using var ctx = new QuotesContext();
    return ctx.Quotes.ToList();
}

// Variant 2: no tracking
[Benchmark]
public List<Quote> WithAsNoTracking()
{
    using var ctx = new QuotesContext();
    return ctx.Quotes.AsNoTracking().ToList();
}
```

The benchmark class has `[MemoryDiagnoser]`, so BenchmarkDotNet reports both **time** and **allocated memory**. Before measuring, `[GlobalSetup]` runs both methods once and stops with an error unless each returns exactly 10,000 rows.

## Key concepts

### The change tracker

A `DbContext` keeps a list of the entities it has loaded or been given. This list is the **change tracker**. For each tracked entity, EF stores:

- the entity object itself,
- a **snapshot** (a copy) of its original values,
- its **state**.

When you call `SaveChanges()`, EF compares each entity with its snapshot. Only the differences become `INSERT`, `UPDATE` or `DELETE` statements.

### Entity states

| State | Meaning | Demo output |
| --- | --- | --- |
| `Detached` | EF does not know about this object | A `new Quote()` before `Add()` |
| `Added` | Will be inserted on `SaveChanges()` | After `ctx.Quotes.Add(...)` |
| `Unchanged` | Loaded and not changed since | Right after a normal query |
| `Modified` | A property changed, so it will be updated | After `quote.Likes += 1` |
| `Deleted` | Will be deleted on `SaveChanges()` | (not shown in the demo) |

Example from the demo: a quote is loaded (`Unchanged`), `Likes` is changed (`Modified`), and `SaveChanges()` writes 1 row and sets it back to `Unchanged`. The demo runs this inside a transaction and rolls it back, so the seeded data never changes.

### Identity resolution

**Simple rule:** inside one `DbContext`, one database row is one C# object.

If two different queries return the same row, a tracking context gives you **the same object** both times. It does not create a copy.

```csharp
var a = ctx.Quotes.First(q => q.Id == 1);
var b = ctx.Quotes.Where(q => q.Text == "Quote number 00001").First(); // other query, same row
ReferenceEquals(a, b);   // True  -> same object in memory
```

With `AsNoTracking()`, EF does not remember what it loaded, so each query creates **new objects**:

```csharp
var a = ctx.Quotes.AsNoTracking().First(q => q.Id == 1);
var b = ctx.Quotes.AsNoTracking().Where(q => q.Text == "Quote number 00001").First();
ReferenceEquals(a, b);   // False -> two separate objects for the same row
```

The demo also shows a side effect of identity resolution. When a tracked object is changed in memory and the same row is queried again, EF returns the existing object with the **in-memory** value. It does not overwrite your object with the database values.

### Why the ChangeTracker entry count differs

| Query | Rows returned | `ChangeTracker.Entries().Count()` |
| --- | --- | --- |
| `ctx.Quotes.ToList()` | 10,000 | **10,000** |
| `ctx.Quotes.AsNoTracking().ToList()` | 10,000 | **0** |

A tracking query registers **every** row it returns: one entry, one snapshot and one identity-map lookup per row. `AsNoTracking()` skips all of that and only creates the `Quote` objects. That extra per-row work is exactly what the benchmark measures. Tracking took more time and allocated more than twice the memory (see [Results.md](Results.md)).

### Why SaveChanges ignores AsNoTracking changes

```csharp
var quote = ctx.Quotes.AsNoTracking().First(q => q.Id == 2);
quote.Likes += 100;          // state = Detached
ctx.SaveChanges();           // returns 0: nothing written
```

EF only saves changes to entities it tracks. The no-tracking quote is `Detached`, so EF never sees the change. The demo reads the row again with a new context and confirms the database still has the original value (74).

## When NOT to use AsNoTracking

> **Do not use `AsNoTracking()` when you load entities in order to change or delete them and then call `SaveChanges()`: EF is not tracking them, so the changes are silently not saved.**

Use `AsNoTracking()` for **read-only** queries, such as lists, reports, API `GET` endpoints and exports.

## Design decisions

| Decision | Why |
| --- | --- |
| One `Program.cs`, no repositories or interfaces | The exercise is about EF Core behaviour, so extra layers would only hide it |
| SQLite file database | No server or Docker needed, and it gives real SQL and I/O, unlike the InMemory provider |
| `EnsureCreated()` instead of migrations | Demo database with a fixed schema, no schema changes over time |
| Formula-based seed with fixed `Id`s, one `SaveChanges()` | Identical data on every run, and EF batches the 10,000 inserts in one transaction |
| Seeder skips when 10,000 rows already exist | Running the app many times never duplicates data |
| New `DbContext` inside each benchmark method | Every measured read starts with an empty change tracker |
| BenchmarkDotNet with `[MemoryDiagnoser]` | Handles warm-up, many iterations, outlier removal and exact allocation counting |
| `QuotesContext(logSql: true)` option | Ready for Day 10 Task 2 (SQL logging) without changing the class |

## Challenges and fixes

| Problem | Fix |
| --- | --- |
| EF Core Sqlite **10.0.0** pulled in `SQLitePCLRaw.lib.e_sqlite3` 2.1.11, which has a known high-severity vulnerability (NuGet warning NU1903) | Upgraded to **10.0.16**, the latest EF Core 10 patch. The warning is gone. |
| BenchmarkDotNet runs benchmarks in a **separate process** from a different folder, so a relative path like `Data Source=quotes.db` would point to a different, empty file | The database path is built from `[CallerFilePath]`, the project folder fixed at compile time. The demo and the benchmark process use the same `quotes.db`. |
| The entity-states demo calls `SaveChanges()`, which would change the seeded data | It runs inside a transaction that is rolled back. |

## Interview questions and answers

**1. What is the EF Core change tracker?**
It is the part of `DbContext` that remembers the entities it loaded, their original values and their state. On `SaveChanges()`, it compares current values with the originals and generates only the needed SQL.

**2. What is identity resolution?**
Inside one tracking `DbContext`, each database row maps to exactly one object. Loading the same row twice returns the same instance, so `ReferenceEquals` is `true`.

**3. What does `AsNoTracking()` do?**
It tells EF not to register the results in the change tracker: no entry, no snapshot, no identity map. Results are plain objects in the `Detached` state.

**4. Why is `AsNoTracking()` faster?**
EF skips the per-row tracking work. In this exercise, reading 10,000 rows took 23.00 ms instead of 43.89 ms and allocated 4.63 MB instead of 10.09 MB.

**5. When should you not use `AsNoTracking()`?**
When you will update or delete the loaded entities with `SaveChanges()`. Untracked changes are silently ignored.

**6. What are the entity states?**
`Detached`, `Added`, `Unchanged`, `Modified` and `Deleted`. `SaveChanges()` inserts `Added`, updates `Modified` and deletes `Deleted` entities.

**7. Can you save an entity that was loaded with `AsNoTracking()`?**
Yes. Attach it first with `ctx.Update(entity)` or `ctx.Attach(entity)` and set the changed properties. `Update` marks all columns as modified, so it writes every column, not just the changed one.

**8. What is `AsNoTrackingWithIdentityResolution()`?**
A middle option. The results are not tracked, but the same row still becomes one object within that query. It is useful for read-only queries with `Include` where the same related entity appears many times.

**9. Can you make no-tracking the default?**
Yes. Call `optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)`, then use `AsTracking()` on the queries that need updates. This suits read-heavy apps.

**10. Why use BenchmarkDotNet instead of a `Stopwatch`?**
A single `Stopwatch` measurement includes JIT compilation, cold caches and random noise. BenchmarkDotNet warms up, runs many iterations, removes outliers, reports statistics, and with `[MemoryDiagnoser]` measures allocated bytes exactly.

**11. Does a tracked entity get refreshed when you query it again?**
No. By default EF returns the existing tracked instance and keeps its current in-memory values. Use a new context, `ctx.Entry(e).Reload()`, or a no-tracking query to get fresh database values.

**12. Why create a new `DbContext` in each benchmark call?**
A `DbContext` is meant to be short-lived (one unit of work). Reusing one would make the tracking benchmark slower each time as the tracker grows, and later reads would hit the identity map. That would not be a fair comparison.

## 30–60 second interview explanation

> "I built a small .NET 10 console app with EF Core and SQLite and seeded 10,000 quotes deterministically. I showed that a tracking `DbContext` does identity resolution: two different queries for the same row return the same object, and `ReferenceEquals` is true. With `AsNoTracking` they are separate objects. I printed the entity states as an entity moves from `Detached` to `Added`, or from `Unchanged` to `Modified`. I also showed that changing a no-tracking entity and calling `SaveChanges` writes 0 rows. Then I benchmarked reading all 10,000 rows with BenchmarkDotNet and `MemoryDiagnoser`. `AsNoTracking` was about 48% faster, 23 ms versus 44 ms, and allocated 54% less memory, 4.6 MB versus 10.1 MB, because EF skips creating a tracking entry and a snapshot for each row. The rule I took away: use `AsNoTracking` for read-only queries, but never when you plan to update the entities with `SaveChanges`."

## Future improvements

- Add an `AsNoTrackingWithIdentityResolution()` benchmark as a third variant.
- Benchmark with different row counts (100, 1,000, 10,000) to show how the cost grows.
- Run the same benchmark against SQL Server to compare providers.
- Add a projection benchmark (`Select` into a DTO), which is part of Day 10 Task 2.
