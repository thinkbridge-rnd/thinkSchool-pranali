# Day 7 – Piece 2: Window Functions

## Objective

Write a query that returns, **per author, each quote** with:

1. a **running count** of quotes by that author;
2. the **gap** since their previous quote, using `LAG()`.

## Files

| File                            | Purpose                                                                   |
| ------------------------------- | ------------------------------------------------------------------------- |
| `running-count-gaps.sql`        | **The solution**: one `SELECT`, one named window, all 22 quotes           |
| `verify.sql`                    | 10 independent, read-only checks of the running count, the gaps and the edge cases |
| `evidences/01-results.txt`      | Actual output of the solution                                             |
| `evidences/02-verification.txt` | Actual output of the checks                                               |

## Database and data

Piece 2 uses the **real Quotes API database**, `Day7/QuotesApi/quotes.db`, and the same 22 quotes as Piece 1.

- Piece 2 has no seed script and no database of its own. The quotes were inserted once by `Day7/piece1/seed.sql`, and Piece 2 only reads them.
- Both scripts are read-only: every statement is a `SELECT`.
- They ran on a byte-identical copy of the database (see [How to run](#how-to-run)). The live database's SHA-256, `9C8FD9D0…F87267`, was the same before and after.

### The `Quotes` columns used

| Column      | Type (SQLite) | Notes                                                                  |
| ----------- | ------------- | ---------------------------------------------------------------------- |
| `Id`        | INTEGER       | Primary key. Only used to order quotes that share a timestamp          |
| `Author`    | TEXT          | Authors are grouped by this value; there is no `Authors` table         |
| `Text`      | TEXT          | The quote                                                              |
| `CreatedAt` | TEXT          | Creation time, UTC, added by the `AddQuoteCreatedAt` EF Core migration |

**Format of `CreatedAt`.** EF Core stores the `DateTimeOffset` as text in the format `yyyy-MM-dd HH:mm:ss[.fraction]+00:00`. For example:

- `2026-11-28 18:45:00+00:00`;
- `2026-11-20 08:30:00.5+00:00`, where EF Core writes half a second as `.5`.

SQLite's `julianday()` reads this format, including the `+00:00` offset and the fraction. Piece 1's `verify.sql` showed that comparing the text gives the same order as comparing the times.

### The 22 quotes in time order

| Author          | Quotes | Ids in time order  | Notes                                                    |
| --------------- | ------ | ------------------ | -------------------------------------------------------- |
| Albert Einstein | 6      | 1, 2, 3, 4, 5, 6   | Ids 5 and 6 share `2026-11-28 18:45:00+00:00`            |
| Mark Twain      | 5      | 11, 7, 9, 10, 8    | Time order is **not** Id order: Id 11 is his first quote |
| Maya Angelou    | 4      | 12, 13, 15, 14     | Id 15 (`23:59:59`) is 1 second before Id 14 (`00:00:00`) |
| Confucius       | 3      | 16, 18, 17         | Id 18 (`08:30:00`) is 0.5 seconds before Id 17 (`08:30:00.5`) |
| Marcus Aurelius | 2      | 19, 20             |                                                          |
| Oscar Wilde     | 2      | 22, 21             | Id 22 is the older quote                                 |

Every author has at least 2 quotes, so every author has one `NULL` gap (on their first quote) and at least one real gap.

## Solution (`running-count-gaps.sql`)

```sql
SELECT
    "Author",
    "Id",
    "CreatedAt",
    "Text",
    COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
    LAG("CreatedAt") OVER byAuthor                                            AS "PreviousCreatedAt",
    ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays",
    ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
FROM "Quotes"
WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
ORDER BY "Author", "CreatedAt", "Id";
```

### How it works

#### 1. The named window `byAuthor`

```sql
WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
```

- `PARTITION BY "Author"` gives every author their own sequence of quotes. The window functions never look across authors.
- `ORDER BY "CreatedAt", "Id"` puts each sequence in time order. `Id` only decides the order of quotes with the same timestamp (Einstein's Ids 5 and 6), so the result is the same on every run.
- The window is defined **once** and used by `COUNT()` and both `LAG()` calls, so they are guaranteed to use the same partitions and the same order.

#### 2. The running count: `COUNT(*) OVER`

```sql
COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)
```

- The **frame** `ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW` covers the author's rows from their first quote up to the current row. `COUNT(*)` counts them: 1, 2, 3, …
- `OVER (byAuthor ROWS …)` reuses the named window and adds the frame to it.
- **Why the frame is written out:**
  - Without a frame, a window with `ORDER BY` uses `RANGE BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW`.
  - `RANGE` treats rows with equal sort values as **peers** and counts them together. If the window were ordered by `CreatedAt` alone, Einstein's Ids 5 and 6 would **both** get 6 (check 10).
  - `ROWS` counts physical rows, so they get 5 and 6.
  - With `Id` in the order there are no peers, so `RANGE` would give the same result here. The explicit `ROWS` frame still states the intent and stays correct if the order changes.

#### 3. `LAG()`: the previous quote

```sql
LAG("CreatedAt") OVER byAuthor
```

- `LAG()` returns a value from the **previous row in the same partition and order**: the author's previous quote in **time**, not the previous Id.
- Mark Twain shows the difference: his quotes in time order are Ids 11, 7, 9, 10, 8. The quote before Id 8 is Id 10, and Id 11, his highest Id, has no previous quote (check 9).
- The value is shown as `PreviousCreatedAt`, so every gap can be checked by eye.

#### 4. `GapDays` and `GapSeconds`

```sql
ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2)              AS "GapDays"
ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1)    AS "GapSeconds"
```

- `julianday()` turns a timestamp into a fractional day number, so subtracting two of them gives the **elapsed time in days**, including part days.
- **`GapDays`** rounds that to 2 decimals. For example, 13 days 5 h 30 min is 13.23.
- **`GapSeconds`** multiplies it by 86,400 (seconds in a day) and rounds to 1 decimal.
- Why both are shown: three gaps are smaller than 0.005 days, so they all round to `GapDays = 0`. `GapSeconds` tells them apart:

  | Author          | Previous Id → Id | Timestamps                            | GapDays | GapSeconds |
  | --------------- | ---------------- | ------------------------------------- | ------- | ---------- |
  | Albert Einstein | 5 → 6            | both `2026-11-28 18:45:00`            | 0       | **0**      |
  | Confucius       | 18 → 17          | `08:30:00` → `08:30:00.5`             | 0       | **0.5**    |
  | Maya Angelou    | 15 → 14          | `11-30 23:59:59` → `12-01 00:00:00`   | 0       | **1**      |

- **Precision:** a `julianday()` value is stored as a double. Around year 2026 it is accurate to well under a millisecond, so rounding to 0.1 second is safe.
- SQLite prints rounded numbers without trailing zeros, so 12.60 appears as `12.6`.

#### 5. Why the first quote of each author has a `NULL` gap

`LAG()` looks for the previous row **inside the partition**. An author's first quote has none, so `LAG()` returns `NULL`.

Any arithmetic with `NULL` gives `NULL`, so both gaps are `NULL` too. This is correct: "no previous quote" is not the same as "a gap of 0". (`LAG(x, 1, default)` could supply a default, but there is no meaningful date to use.)

#### 6. Result order

`ORDER BY "Author", "CreatedAt", "Id"` lists each author's quotes together in time order, the same order as the window. Each running count therefore reads 1, 2, 3 from top to bottom.

## Actual result (22 rows)

From `evidences/01-results.txt` (SQLite 3.49.1, read-only, on a copy of the database):

| Author          | Id | CreatedAt                   | Text                                                                                                                | RunningCount | PreviousCreatedAt         | GapDays | GapSeconds |
| --------------- | -- | --------------------------- | ------------------------------------------------------------------------------------------------------------------- | ------------ | ------------------------- | ------- | ---------- |
| Albert Einstein | 1  | 2026-10-02 09:00:00+00:00   | Imagination is more important than knowledge.                                                                       | 1            | NULL                      | NULL    | NULL       |
| Albert Einstein | 2  | 2026-10-15 14:30:00+00:00   | Life is like riding a bicycle. To keep your balance you must keep moving.                                           | 2            | 2026-10-02 09:00:00+00:00 | 13.23   | 1143000    |
| Albert Einstein | 3  | 2026-11-03 08:15:00+00:00   | Try not to become a man of success, but rather try to become a man of value.                                        | 3            | 2026-10-15 14:30:00+00:00 | 18.74   | 1619100    |
| Albert Einstein | 4  | 2026-11-10 10:00:00+00:00   | Anyone who has never made a mistake has never tried anything new.                                                   | 4            | 2026-11-03 08:15:00+00:00 | 7.07    | 611100     |
| Albert Einstein | 5  | 2026-11-28 18:45:00+00:00   | The important thing is not to stop questioning.                                                                     | 5            | 2026-11-10 10:00:00+00:00 | 18.36   | 1586700    |
| Albert Einstein | 6  | 2026-11-28 18:45:00+00:00   | Weakness of attitude becomes weakness of character.                                                                 | 6            | 2026-11-28 18:45:00+00:00 | 0       | 0          |
| Confucius       | 16 | 2026-10-12 06:45:00+00:00   | It does not matter how slowly you go as long as you do not stop.                                                    | 1            | NULL                      | NULL    | NULL       |
| Confucius       | 18 | 2026-11-20 08:30:00+00:00   | Our greatest glory is not in never falling, but in rising every time we fall.                                       | 2            | 2026-10-12 06:45:00+00:00 | 39.07   | 3375900    |
| Confucius       | 17 | 2026-11-20 08:30:00.5+00:00 | Real knowledge is to know the extent of one's ignorance.                                                            | 3            | 2026-11-20 08:30:00+00:00 | 0       | 0.5        |
| Marcus Aurelius | 19 | 2026-10-25 17:00:00+00:00   | The happiness of your life depends upon the quality of your thoughts.                                               | 1            | NULL                      | NULL    | NULL       |
| Marcus Aurelius | 20 | 2026-11-25 12:00:00+00:00   | Waste no more time arguing about what a good man should be. Be one.                                                 | 2            | 2026-10-25 17:00:00+00:00 | 30.79   | 2660400    |
| Mark Twain      | 11 | 2026-10-01 06:00:00+00:00   | The man who does not read has no advantage over the man who cannot read.                                            | 1            | NULL                      | NULL    | NULL       |
| Mark Twain      | 7  | 2026-10-05 07:30:00+00:00   | The secret of getting ahead is getting started.                                                                     | 2            | 2026-10-01 06:00:00+00:00 | 4.06    | 351000     |
| Mark Twain      | 9  | 2026-10-20 11:00:00+00:00   | Kindness is the language which the deaf can hear and the blind can see.                                             | 3            | 2026-10-05 07:30:00+00:00 | 15.15   | 1308600    |
| Mark Twain      | 10 | 2026-11-12 19:05:00+00:00   | Courage is resistance to fear, mastery of fear, not absence of fear.                                                | 4            | 2026-10-20 11:00:00+00:00 | 23.34   | 2016300    |
| Mark Twain      | 8  | 2026-12-05 16:20:00+00:00   | If you tell the truth, you don't have to remember anything.                                                         | 5            | 2026-11-12 19:05:00+00:00 | 22.89   | 1977300    |
| Maya Angelou    | 12 | 2026-10-08 13:45:00+00:00   | We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty. | 1            | NULL                      | NULL    | NULL       |
| Maya Angelou    | 13 | 2026-11-18 09:30:00+00:00   | Try to be a rainbow in someone's cloud.                                                                             | 2            | 2026-10-08 13:45:00+00:00 | 40.82   | 3527100    |
| Maya Angelou    | 15 | 2026-11-30 23:59:59+00:00   | Nothing will work unless you do.                                                                                    | 3            | 2026-11-18 09:30:00+00:00 | 12.6    | 1088999    |
| Maya Angelou    | 14 | 2026-12-01 00:00:00+00:00   | You will face many defeats in life, but never let yourself be defeated.                                             | 4            | 2026-11-30 23:59:59+00:00 | 0       | 1          |
| Oscar Wilde     | 22 | 2026-10-30 20:10:00+00:00   | Experience is the name everyone gives to their mistakes.                                                            | 1            | NULL                      | NULL    | NULL       |
| Oscar Wilde     | 21 | 2026-11-25 12:00:00+00:00   | To love oneself is the beginning of a lifelong romance.                                                             | 2            | 2026-10-30 20:10:00+00:00 | 25.66   | 2217000    |

What to notice:

- **Running counts** end at 6, 5, 4, 3, 2 and 2, the same totals as Piece 1.
- **6 `NULL` gaps**, one on each author's first quote.
- **Mark Twain** is listed in time order (11, 7, 9, 10, 8). `LAG()` follows that order, not the Ids.
- **The three gaps under 0.005 days** show `GapDays = 0` but `GapSeconds` 0, 0.5 and 1.

## Verification (`verify.sql`)

- Every check rebuilds the solution with the same window, frame and formulas. The two must be kept identical.
- The expected values in check 2 were worked out **by hand** from the timestamps in `seed.sql`, independently of the query.
- The actual output is in `evidences/02-verification.txt`.

| #  | Check                                                                                                 | Result                                                                                       |
| -- | ----------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| 1  | Every quote appears exactly once                                                                      | 22 rows, 22 distinct Ids, 22 in the table ✅                                                  |
| 2  | Every row against the hand-worked values: running count, previous timestamp, GapSeconds, GapDays      | **22 of 22 match** ✅                                                                         |
| 3  | Running count = `ROW_NUMBER()` over the same order                                                    | 22 compared, 0 mismatches ✅                                                                  |
| 4  | Final running count per author = `GROUP BY` total                                                     | 6 authors, 0 mismatches (6, 5, 4, 3, 2, 2) ✅                                                 |
| 5  | `NULL` gaps only on each author's first quote                                                         | 6 `NULL` gaps; 0 on later quotes; 0 first quotes with a gap ✅                                |
| 6  | Gaps recalculated **without `LAG()`**: rows numbered, then self-joined to the row numbered just before | 22 compared, 0 `GapDays` and 0 `GapSeconds` mismatches ✅                                     |
| 7  | Sum of each author's `GapSeconds` = last − first `CreatedAt`                                          | 6 authors, 0 outside the tolerance (0.05 s per gap); largest difference 0 s ✅               |
| 8  | The three gaps that round to 0 days                                                                   | `GapSeconds` 0 (Einstein 5 → 6), 0.5 (Confucius 18 → 17), 1 (Angelou 15 → 14) ✅             |
| 9  | Mark Twain: `LAG()` follows time, not Id                                                              | Previous Id by time: NULL, 11, 7, 9, 10 for Ids 11, 7, 9, 10, 8 ✅                           |
| 10 | `ROWS` versus `RANGE` on Einstein's equal timestamps                                                  | Ids 5 and 6: `ROWS` → 5, 6; default frame → **6, 6**; `RANGE` with `Id` in the order → 5, 6 ✅ |

Check 9 in detail:

| Id | CreatedAt           | RunningCount | Previous Id by time (solution) | Previous Id if ordered by Id |
| -- | ------------------- | ------------ | ------------------------------ | ---------------------------- |
| 11 | 2026-10-01 06:00:00 | 1            | NULL                           | 10                           |
| 7  | 2026-10-05 07:30:00 | 2            | 11                             | NULL                         |
| 9  | 2026-10-20 11:00:00 | 3            | 7                              | 8                            |
| 10 | 2026-11-12 19:05:00 | 4            | 9                              | 9                            |
| 8  | 2026-12-05 16:20:00 | 5            | 10                             | 7                            |

Ordered by Id, `LAG()` would treat quote 7 as Twain's first quote and give quote 11 a "previous" quote that was written later.

Check 10 in detail:

| Id  | CreatedAt           | `ROWS` (solution) | Default frame, `ORDER BY CreatedAt` only | `RANGE`, `ORDER BY CreatedAt, Id` |
| --- | ------------------- | ----------------- | ---------------------------------------- | --------------------------------- |
| 1–4 | …                   | 1, 2, 3, 4        | 1, 2, 3, 4                               | 1, 2, 3, 4                        |
| 5   | 2026-11-28 18:45:00 | 5                 | **6**                                    | 5                                 |
| 6   | 2026-11-28 18:45:00 | 6                 | **6**                                    | 6                                 |

## How to run

The SQLite command-line tool (`sqlite3`) is **not installed** on this machine, so the scripts are run with a small .NET console program that uses `Microsoft.Data.Sqlite`. The steps below were tested in this environment (Windows, PowerShell, .NET SDK 10) from an empty folder. The test used a different temporary folder; everything else was identical.

**1. Create the runner (once).**

```powershell
$runner = "$env:TEMP\sqlrunner"
dotnet new console -o $runner
dotnet add $runner package Microsoft.Data.Sqlite --version 10.0.0
```

Replace the generated `$runner\Program.cs` with:

```csharp
using Microsoft.Data.Sqlite;
// usage: dbpeek <db> <sql file>...   Runs each file and prints every result set as a table.
var readOnly = args[0] == "--readonly";
if (readOnly) args = args.Skip(1).ToArray();
var db = args[0];
if (readOnly && !File.Exists(db)) throw new FileNotFoundException(db);
using var c = new SqliteConnection($"Data Source={db}" + (readOnly ? ";Mode=ReadOnly" : ""));
c.Open();
using (var v = c.CreateCommand()) { v.CommandText = "select sqlite_version()"; Console.WriteLine($"SQLite {v.ExecuteScalar()} | database: {Path.GetFileName(db)}" + (readOnly ? " (read-only)" : "")); }
foreach (var file in args.Skip(1))
{
    Console.WriteLine($"\n### {Path.GetFileName(file)}");
    using var cmd = c.CreateCommand();
    cmd.CommandText = File.ReadAllText(file);
    using var r = cmd.ExecuteReader();
    do
    {
        if (r.FieldCount == 0) continue;
        var cols = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToArray();
        var rows = new List<string[]>();
        while (r.Read()) rows.Add(Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "NULL" : r.GetValue(i).ToString()!).ToArray());
        var w = cols.Select((h, i) => Math.Max(h.Length, rows.Count == 0 ? 0 : rows.Max(x => x[i].Length))).ToArray();
        string Line(string[] x) => "| " + string.Join(" | ", x.Select((s, i) => s.PadRight(w[i]))) + " |";
        Console.WriteLine(Line(cols));
        Console.WriteLine("|" + string.Join("|", w.Select(n => new string('-', n + 2))) + "|");
        foreach (var row in rows) Console.WriteLine(Line(row));
        Console.WriteLine($"({rows.Count} rows)");
    } while (r.NextResult());
}
```

With `--readonly` it opens the database with `Mode=ReadOnly`, runs each SQL file, and prints every result set as a table.

**2. Copy the database (from the repository root).**

The live database uses WAL mode: opening it, even read-only, creates `quotes.db-wal` and `quotes.db-shm` next to it. The scripts therefore run on a byte-identical copy:

```powershell
$copy = "$env:TEMP\day7-piece2\quotes.db"
New-Item -ItemType Directory -Force (Split-Path $copy) | Out-Null
Copy-Item Day7\QuotesApi\quotes.db $copy -Force
(Get-FileHash Day7\QuotesApi\quotes.db).Hash
(Get-FileHash $copy).Hash
```

The two hashes must be equal; both were `9C8FD9D0…F87267`.

**3. Run the scripts on the copy.**

```powershell
dotnet run --project $runner -- --readonly $copy Day7\piece2\running-count-gaps.sql
dotnet run --project $runner -- --readonly $copy Day7\piece2\verify.sql
```

- Compare the output with `evidences/01-results.txt` and `evidences/02-verification.txt`.
- Before the output, `dotnet run` prints a build warning, `NU1903`, about the `SQLitePCLRaw.lib.e_sqlite3` package. It comes from the package version, not from the SQL. Apart from that line, the output of these steps was identical to the evidence files.

**VS Code.** The SQL Server extension (`ms-mssql.mssql`) may underline the `WINDOW` clause and other SQLite-only syntax. These are dialect warnings: both scripts run without errors in SQLite.

**SQL Server.** The same query works with these changes:

- `julianday()` is not available. Use `DATEDIFF_BIG(millisecond, prev, cur) / 1000.0` for seconds and divide by 86,400 for days;
- `CreatedAt` is a `datetimeoffset` column (the API's SQL Server migration);
- the `WINDOW` clause needs SQL Server 2022 or newer.

## Notes

- **Author names are compared as text,** as in Piece 1. Different spellings of a name would count as different authors.
- **No index on `Author` or `CreatedAt`.** That is fine for 22 rows. On a large table, an index on `(Author, CreatedAt, Id)` would match the window's partition and order.
- **The quotes are sample data** inserted by `seed.sql`. They are well-known and commonly attributed to these authors; the attributions were not checked against original sources.

## Interview questions

**What is the difference between `GROUP BY` and a window function?**
`GROUP BY` collapses each group into one row. A window function calculates over a group of rows but keeps **every** row, so each quote can show its own running count and its own previous quote.

**What does `PARTITION BY` do?**
It splits the rows into independent groups for the window function. Here every author gets their own running count and their own `LAG()` sequence, so the window never looks across authors.

**What is the difference between `ROWS` and `RANGE`?**
`ROWS` counts physical rows. `RANGE` counts by value: rows with the same sort value are peers and are included together. Without an explicit frame, a window with `ORDER BY` uses `RANGE … CURRENT ROW`, which double-counts ties (check 10).

**Why does `LAG()` return `NULL` on the first row?**
There is no previous row in the partition. `LAG(x, 1, default)` can supply a default, but for a date there is no meaningful one.

**Why define a named window?**
`COUNT()` and `LAG()` must use exactly the same partition and order. Writing it once in `WINDOW byAuthor AS (…)` guarantees that, and keeps the `SELECT` list short.

**Why order the window by `CreatedAt, Id` and not just `CreatedAt`?**
Two of Einstein's quotes share a timestamp. Without `Id`, their order, and therefore their running counts and `LAG()` values, is not guaranteed to be the same on every run.
