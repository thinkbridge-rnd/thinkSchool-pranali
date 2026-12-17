# Day 10 – Piece 1: Results

All values below were copied from real console output. No number was changed or rounded in the tables.

## Environment

| Item | Value |
| --- | --- |
| Machine | 12th Gen Intel Core i5-1235U 1.30GHz, 1 CPU, 12 logical and 10 physical cores |
| OS | Windows 11 (10.0.26300.10248) |
| .NET SDK / runtime | SDK 10.0.404, runtime .NET 10.0.15, X64 RyuJIT x86-64-v3 |
| Packages | Microsoft.EntityFrameworkCore.Sqlite 10.0.16, BenchmarkDotNet 0.15.8 |
| Build | Release, 0 warnings, 0 errors |
| Data | 10,000 deterministic `Quote` rows in SQLite (`quotes.db`) |

## 1. Change tracker demos

Command: `dotnet run -c Release`

```
Database seeded: 10000 quotes inserted.

=== 1. Normal tracking and entity states ===
New object, not added yet     -> Detached
After Quotes.Add()            -> Added
Loaded with a normal query    -> Unchanged
After changing Likes          -> Modified
SaveChanges() rows written    -> 1
After SaveChanges()           -> Unchanged
(transaction rolled back: database unchanged)

=== 2. Identity resolution ===
Tracking:     ReferenceEquals(a, b) = True
Tracking:     ChangeTracker entries = 1
Tracking:     re-queried Text       = "Changed in memory only" (same object, not refreshed)
AsNoTracking: ReferenceEquals(a, b) = False
AsNoTracking: ChangeTracker entries = 0

=== 3. AsNoTracking + SaveChanges ===
Changed Likes 74 -> 174, state = Detached
SaveChanges() rows written    -> 0
Likes in database             -> 74 (change was NOT persisted)

=== 4. ChangeTracker entries after reading all quotes ===
Tracking:     rows = 10000, tracked entries = 10000
AsNoTracking: rows = 10000, tracked entries = 0
```

A second run printed `Database ready: 10000 quotes already exist (seeding skipped).`, so seeding does not duplicate data.

### What the demos prove

| Demo | Tracking | AsNoTracking |
| --- | --- | --- |
| Same row loaded by two different queries | **Same object** (`ReferenceEquals = True`) | **Two objects** (`ReferenceEquals = False`) |
| ChangeTracker entries after those 2 queries | 1 (two queries, one row, one entry) | 0 |
| ChangeTracker entries after reading all rows | **10,000** | **0** |
| State after changing a property | `Modified` | `Detached` |
| `SaveChanges()` after the change | 1 row written | **0 rows written**, database still 74 |

## 2. Benchmark: reading 10,000 rows

Command: `dotnet run -c Release -- bench`

Verification printed by `[GlobalSetup]` before measuring:

```
// Verification: WithTracking = 10000 rows, WithAsNoTracking = 10000 rows
```

BenchmarkDotNet summary (copied as printed):

```
BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10248)
12th Gen Intel Core i5-1235U 1.30GHz, 1 CPU, 12 logical and 10 physical cores
.NET SDK 10.0.404
  [Host]     : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v3
  DefaultJob : .NET 10.0.15 (10.0.15, 10.0.1526.53008), X64 RyuJIT x86-64-v3
```

| Method           | Mean     | Error    | StdDev   | Median   | Ratio | RatioSD | Gen0      | Gen1      | Gen2     | Allocated | Alloc Ratio |
|----------------- |---------:|---------:|---------:|---------:|------:|--------:|----------:|----------:|---------:|----------:|------------:|
| WithTracking     | 43.89 ms | 1.457 ms | 4.085 ms | 42.41 ms |  1.01 |    0.13 | 1833.3333 | 1166.6667 | 416.6667 |  10.09 MB |        1.00 |
| WithAsNoTracking | 23.00 ms | 0.450 ms | 0.421 ms | 22.97 ms |  0.53 |    0.05 |  875.0000 |  375.0000 | 125.0000 |   4.63 MB |        0.46 |

```
Outliers
  TrackingBenchmarks.WithTracking: Default     -> 9 outliers were removed (58.18 ms..70.24 ms)
  TrackingBenchmarks.WithAsNoTracking: Default -> 1 outlier  was  removed, 2 outliers were detected (22.11 ms, 24.87 ms)
```

Detailed statistics:

| Statistic | WithTracking | WithAsNoTracking |
| --- | --- | --- |
| Measurements (N, after outlier removal) | 91 | 15 |
| Min | 36.719 ms | 22.111 ms |
| Median | 42.414 ms | 22.965 ms |
| Max | 57.201 ms | 23.790 ms |
| 99.9% confidence interval | [42.433 ms; 45.346 ms] | [22.553 ms; 23.454 ms] |

**Column guide:** *Mean* is the average time per read. *Allocated* is the managed memory allocated per read. *Gen0/1/2* are garbage collections per 1,000 reads. *Ratio* and *Alloc Ratio* compare each method with the baseline (`WithTracking`).

## 3. Improvement calculations

The formulas use the BenchmarkDotNet values above.

### Time

- Time saved: 43.89 ms − 23.00 ms = **20.89 ms per read**
- Reduction: 20.89 ÷ 43.89 = **47.6% less time**
- Speed-up: 43.89 ÷ 23.00 = **1.91× faster**
- Check: BenchmarkDotNet's own *Ratio* column says 0.53, which means about 47% less time. ✔

### Memory

- Memory saved: 10.09 MB − 4.63 MB = **5.46 MB per read**
- Reduction: 5.46 ÷ 10.09 = **54.1% less memory**
- Tracking allocates 10.09 ÷ 4.63 = **2.18×** as much memory
- Check: BenchmarkDotNet's *Alloc Ratio* says 0.46, which means about 54% less. ✔
- Per row (approximate, 1 MB = 1,048,576 bytes): tracking ≈ 1,058 bytes per row, no-tracking ≈ 485 bytes per row. Tracking adds **≈ 573 bytes per row** for the tracking entry and the snapshot.

### Garbage collections (per 1,000 reads)

| Generation | WithTracking | WithAsNoTracking | Reduction |
| --- | --- | --- | --- |
| Gen0 | 1833.3333 | 875.0000 | 52.3% fewer |
| Gen1 | 1166.6667 | 375.0000 | 67.9% fewer |
| Gen2 | 416.6667 | 125.0000 | 70.0% fewer |

Gen2 collections are the most expensive. Tracking objects live until the `DbContext` is disposed, so more of them survive into older generations.

### Summary

| | WithTracking | WithAsNoTracking | Improvement |
| --- | --- | --- | --- |
| Mean time | 43.89 ms | 23.00 ms | **47.6% faster** (1.91×) |
| Allocated | 10.09 MB | 4.63 MB | **54.1% less memory** (2.18×) |
| Tracked entries | 10,000 | 0 | no change-tracking work |

## 4. Caveat: benchmark variability

- The **tracking** benchmark was much noisier than the no-tracking one: StdDev **4.085 ms** vs **0.421 ms**. BenchmarkDotNet removed **9 outliers** (58.18–70.24 ms) from it and ran 91 measurements, because it keeps running until the result is stable.
- The likely cause is the larger allocation: more garbage means more and longer GC pauses, especially Gen2, plus normal laptop noise such as CPU boost and background apps.
- The two confidence intervals do **not** overlap ([42.4; 45.3] ms vs [22.6; 23.5] ms), so the time difference is real, not noise.
- The **memory** numbers are exact (counted, not timed) and do not vary between runs. They are the strongest evidence.
- Absolute times depend on the machine. Another computer will show different milliseconds, but the same direction and a similar ratio are expected.
- Each benchmark call also creates and disposes a `DbContext`. This cost is the same for both methods, so it does not affect the comparison.

## 5. Conclusion

`AsNoTracking()` read the same 10,000 rows in **about half the time** and with **less than half the memory**, because EF skipped creating 10,000 tracking entries and snapshots.

**When not to use it:** do not use `AsNoTracking()` when you load entities in order to change or delete them and then call `SaveChanges()`. EF is not tracking them, so the changes are silently not saved (demo 3: 0 rows written).
