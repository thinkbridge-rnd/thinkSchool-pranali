# Day 7 – Piece 2: Window Functions

## Objective

Write a query that returns, **per author, each quote** with:

1. a **running count** of quotes by that author;
2. the **gap in days** since their previous quote, using `LAG()`.

## Files

| File                          | Purpose                                                                   |
| ----------------------------- | ------------------------------------------------------------------------- |
| `running-count-gaps.sql`      | **The solution**: one statement, one named window, all 31 quotes          |
| `verify.sql`                  | Independent checks of the running count, the gaps and the edge cases      |
| `evidences/01-results.txt`    | Actual output of the solution                                             |
| `evidences/02-verification.txt` | Actual output of the checks, with the database hash before and after    |

## Data: reused from Piece 1, read-only

- **No copy:** Piece 2 has no seed script and no database of its own. Both scripts **only read** the Piece 1 database, `Day7/piece1/quotes-day7.db`. It holds 31 quotes from 12 authors.
- **Read-only:** the database was opened with `Mode=ReadOnly`, and every statement is a `SELECT`.
- **Proof:** its SHA-256 hash was identical before and after the run: `70d2f92c…1add38d2`.
- **Fresh clone:** `quotes-day7.db` is not stored in Git, so first build it with `Day7/piece1/schema-and-seed.sql` (see [How to run](#how-to-run)).

**The dates are sample data.** `CreatedAt` was added only to the Day 7 practice table, as sample timestamps. It is **not** a real creation time from the Quotes API, which has no such column. Piece 1's EXERCISE.md describes the rules used to choose the dates.

| Column      | Type   | Notes                                                     |
| ----------- | ------ | --------------------------------------------------------- |
| `Id`        | INTEGER | Primary key                                              |
| `Author`    | TEXT   | Authors are grouped by this value                         |
| `Text`      | TEXT   |                                                           |
| `CreatedByUserId` | TEXT | Not used here                                       |
| `CreatedAt` | TEXT   | ISO-8601 UTC, for example `2026-07-16 16:30:00`; sample data |

## Solution (`running-count-gaps.sql`)

```sql
SELECT
    "Author",
    "Id",
    "CreatedAt",
    "Text",
    COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
    LAG("CreatedAt") OVER byAuthor                                            AS "PreviousCreatedAt",
    ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
FROM "Quotes"
WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
ORDER BY "Author", "CreatedAt", "Id";
```

### How it works

1. **Named window `byAuthor`.**
   - `PARTITION BY "Author"` gives every author a separate sequence of quotes.
   - `ORDER BY "CreatedAt", "Id"` puts the sequence in time order.
   - Defining the window once in the `WINDOW` clause ensures that the running count and `LAG()` use exactly the same order.
2. **Running count.**
   - `COUNT(*)` over the frame `ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW` counts the author's quotes from their first one up to the current row: 1, 2, 3, …
3. **`LAG()`.**
   - `LAG("CreatedAt")` returns the `CreatedAt` of the **previous row in the same partition**, which is the author's previous quote.
   - It is shown as `PreviousCreatedAt`, so every gap can be checked by eye.
4. **Gap in days.**
   - `julianday()` turns the text timestamp into a fractional day number. Subtracting two of them gives the **elapsed days**, including part days.
   - `ROUND(…, 2)` keeps two decimals. For example, 7 hours 25 minutes is 0.31 days.
5. **Result order.** Grouped by author, then in time order, so each author's running count reads 1, 2, 3 from top to bottom.

### Why the first quote per author has a NULL gap

`LAG()` looks for the previous row **inside the partition**. An author's first quote has no previous quote, so `LAG()` returns `NULL`.

In SQL, any arithmetic with `NULL` gives `NULL`, so `julianday(CreatedAt) - julianday(NULL)` is `NULL`. This is correct: "no previous quote" is not the same as "a gap of 0 days".

A default could be given as `LAG("CreatedAt", 1, …)`, but there is no meaningful date to use, so `NULL` is kept.

### Why `CreatedAt, Id` and an explicit `ROWS` frame

Albert Einstein's Ids 30 and 31 have the **same** `CreatedAt` (`2026-11-10 10:00:00`).

- **`Id` as a tie-breaker:** without it, the order of those two rows is undefined, so `LAG()` and the running count could swap between runs. With `Id`, Id 30 always comes first, which matches Task 1 (where Id 31 was the latest).
- **The frame:**
  - When a window has `ORDER BY` but no frame, the default is `RANGE BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW`.
  - `RANGE` treats rows with equal sort values as **peers** and counts them all together.
  - Check 8 shows the result: ordered by `CreatedAt` alone, Ids 30 and 31 **both** get a count of 5.
  - `ROWS` counts physical rows, so they get 4 and 5.
  - With `Id` in the order, `RANGE` and `ROWS` would give the same result here. The explicit `ROWS` frame still documents the intent and stays correct if the ordering changes.

### Gap units: elapsed days, two decimals

| Option                                       | Twain 22 → 23 (same day, 7 h 25 min apart) |
| -------------------------------------------- | ------------------------------------------ |
| **Elapsed days, rounded (chosen)**           | **0.31**                                   |
| Calendar days (`julianday(date(...))`)       | 0                                          |

Elapsed days keep the time of day, so two quotes on the same day still show a real gap. SQLite prints rounded values without trailing zeros, so `193.30` appears as `193.3` and `0.00` as `0`.

## Actual result (all 31 quotes)

From `evidences/01-results.txt` (SQLite 3.49.1, read-only):

| Author            | Id | CreatedAt           | Text                                                                                                                | RunningCount | PreviousCreatedAt   | GapDays |
| ----------------- | -- | ------------------- | ------------------------------------------------------------------------------------------------------------------- | ------------ | ------------------- | ------- |
| Abraham Lincoln   | 11 | 2026-03-21 07:50:00 | Whatever you are, be a good one.                                                                                    | 1            | NULL                | NULL    |
| Abraham Lincoln   | 27 | 2026-09-30 15:00:00 | I am a slow walker, but I never walk back.                                                                          | 2            | 2026-03-21 07:50:00 | 193.3   |
| Albert Einstein   | 1  | 2026-01-05 09:15:00 | Imagination is more important than knowledge.                                                                       | 1            | NULL                | NULL    |
| Albert Einstein   | 7  | 2026-02-03 10:20:00 | Life is like riding a bicycle. To keep your balance you must keep moving.                                           | 2            | 2026-01-05 09:15:00 | 29.05   |
| Albert Einstein   | 15 | 2026-05-06 10:45:00 | A person who never made a mistake never tried anything new.                                                         | 3            | 2026-02-03 10:20:00 | 92.02   |
| Albert Einstein   | 30 | 2026-11-10 10:00:00 | Try not to become a man of success, but rather try to become a man of value.                                        | 4            | 2026-05-06 10:45:00 | 187.97  |
| Albert Einstein   | 31 | 2026-11-10 10:00:00 | The important thing is not to stop questioning.                                                                     | 5            | 2026-11-10 10:00:00 | 0       |
| Benjamin Franklin | 18 | 2026-06-10 14:00:00 | Well done is better than well said.                                                                                 | 1            | NULL                | NULL    |
| Confucius         | 5  | 2026-01-20 11:00:00 | It does not matter how slowly you go as long as you do not stop.                                                    | 1            | NULL                | NULL    |
| Confucius         | 16 | 2026-05-07 21:10:00 | Real knowledge is to know the extent of one's ignorance.                                                            | 2            | 2026-01-20 11:00:00 | 107.42  |
| Confucius         | 26 | 2026-09-09 09:20:00 | Our greatest glory is not in never falling, but in rising every time we fall.                                       | 3            | 2026-05-07 21:10:00 | 124.51  |
| Lao Tzu           | 13 | 2026-04-03 08:15:00 | A journey of a thousand miles begins with a single step.                                                            | 1            | NULL                | NULL    |
| Mahatma Gandhi    | 10 | 2026-03-04 18:25:00 | Be the change that you wish to see in the world.                                                                    | 1            | NULL                | NULL    |
| Mahatma Gandhi    | 25 | 2026-08-22 13:45:00 | The weak can never forgive. Forgiveness is the attribute of the strong.                                             | 2            | 2026-03-04 18:25:00 | 170.81  |
| Marie Curie       | 9  | 2026-03-01 09:00:00 | Nothing in life is to be feared, it is only to be understood.                                                       | 1            | NULL                | NULL    |
| Marie Curie       | 24 | 2026-08-04 10:10:00 | Be less curious about people and more curious about ideas.                                                          | 2            | 2026-03-01 09:00:00 | 156.05  |
| Mark Twain        | 3  | 2026-01-09 08:05:00 | The secret of getting ahead is getting started.                                                                     | 1            | NULL                | NULL    |
| Mark Twain        | 14 | 2026-04-18 15:05:00 | Kindness is the language which the deaf can hear and the blind can see.                                             | 2            | 2026-01-09 08:05:00 | 99.29   |
| Mark Twain        | 22 | 2026-07-16 09:05:00 | Whenever you find yourself on the side of the majority, it is time to pause and reflect.                            | 3            | 2026-04-18 15:05:00 | 88.75   |
| Mark Twain        | 23 | 2026-07-16 16:30:00 | The man who does not read has no advantage over the man who cannot read.                                            | 4            | 2026-07-16 09:05:00 | 0.31    |
| Maya Angelou      | 2  | 2026-01-06 14:40:00 | There is no greater agony than bearing an untold story inside you.                                                  | 1            | NULL                | NULL    |
| Maya Angelou      | 12 | 2026-04-02 12:30:00 | Nothing will work unless you do.                                                                                    | 2            | 2026-01-06 14:40:00 | 85.91   |
| Maya Angelou      | 20 | 2026-07-01 08:40:00 | If you don't like something, change it. If you can't change it, change your attitude.                               | 3            | 2026-04-02 12:30:00 | 89.84   |
| Maya Angelou      | 28 | 2026-10-14 11:30:00 | We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty. | 4            | 2026-07-01 08:40:00 | 105.12  |
| Nelson Mandela    | 6  | 2026-02-02 16:45:00 | It always seems impossible until it's done.                                                                         | 1            | NULL                | NULL    |
| Nelson Mandela    | 19 | 2026-06-11 11:20:00 | Education is the most powerful weapon which you can use to change the world.                                        | 2            | 2026-02-02 16:45:00 | 128.77  |
| Oscar Wilde       | 4  | 2026-01-14 19:30:00 | Be yourself; everyone else is already taken.                                                                        | 1            | NULL                | NULL    |
| Oscar Wilde       | 17 | 2026-05-29 09:35:00 | Experience is simply the name we give our mistakes.                                                                 | 2            | 2026-01-14 19:30:00 | 134.59  |
| Oscar Wilde       | 29 | 2026-10-27 18:15:00 | To live is the rarest thing in the world. Most people exist, that is all.                                           | 3            | 2026-05-29 09:35:00 | 151.36  |
| Steve Jobs        | 8  | 2026-02-17 13:10:00 | Stay hungry, stay foolish.                                                                                          | 1            | NULL                | NULL    |
| Steve Jobs        | 21 | 2026-07-15 17:55:00 | Design is not just what it looks like and feels like. Design is how it works.                                       | 2            | 2026-02-17 13:10:00 | 148.2   |

### Edge cases in the result

- **Einstein's timestamp tie (Ids 30 → 31):**
  - both rows are at `2026-11-10 10:00:00`, so the gap is **0**;
  - the running counts are still **4 and 5**, because `Id` fixes their order.
- **Twain's fractional-day gap (Ids 22 → 23):** 09:05 to 16:30 on the same day is 7 h 25 min, which is 7.4167 / 24 = 0.309 days, rounded to **0.31**.
- **Authors with only one quote** (Benjamin Franklin and Lao Tzu): running count **1**, gap **NULL**.
- **Each author's final running count** equals their Task 1 quote count (Einstein 5, Twain 4, Angelou 4, …).

## Verification

From `evidences/02-verification.txt`:

| # | Check | Result |
| - | ----- | ------ |
| 1 | Every quote appears exactly once | 31 rows, 31 distinct Ids, 31 in the table ✅ |
| 2 | Running count = `ROW_NUMBER()` over the same order | 31 compared, **0 mismatches** ✅ |
| 3 | Final running count per author = `GROUP BY` total | 12 authors, **0 / 0** with `EXCEPT` in both directions ✅ |
| 4 | `NULL` gaps only on each author's first quote | 12 `NULL` gaps; 0 on later quotes; 0 first quotes with a gap ✅ |
| 5 | Gaps recalculated **without `LAG()`** (rows numbered, then self-joined to the previous number) | 31 compared, **0 mismatches** ✅ |
| 6 | Sum of each author's gaps = last − first `CreatedAt` | 12 authors, 0 outside the rounding tolerance (largest difference 0.0088 days) ✅ |
| 7 | Edge cases: Einstein 30/31, Twain 22/23, Lao Tzu, Franklin | As listed above ✅ |
| 8 | The frame mistake, shown on purpose (default frame, ordered by `CreatedAt` only) | Ids 30 and 31 both get **5**; the solution gives 4 and 5 ✅ |
| – | Piece 1 database unchanged | SHA-256 identical before and after; no `-wal`, `-shm` or `-journal` files created ✅ |

Notes on two checks:

- **Check 5** is independent of `LAG()`: it finds each quote's previous quote through `ROW_NUMBER()` and a self-join (`prev.RowNum = cur.RowNum - 1`).
- **Check 6** needs a small tolerance because each gap is rounded to 0.01 before it is added up.

## How to run

**Requirement:** build the Piece 1 database first. Only its script is read; Piece 1 itself is not changed.

The SQLite command-line tool (`sqlite3`) was not installed on this machine. I ran the scripts with a small .NET program using `Microsoft.Data.Sqlite` (SQLite 3.49.1), which opened the database with `Mode=ReadOnly`. With `sqlite3`, the equivalent is:

```powershell
# Once, if Day7\piece1\quotes-day7.db does not exist yet
cd Day7\piece1
Get-Content schema-and-seed.sql -Raw | sqlite3 quotes-day7.db

# Piece 2: read-only
cd ..\piece2
Get-Content running-count-gaps.sql -Raw | sqlite3 -readonly -header -column ..\piece1\quotes-day7.db
Get-Content verify.sql -Raw | sqlite3 -readonly -header -column ..\piece1\quotes-day7.db
```

- **SQL Server:**
  - `julianday()` would become `DATEDIFF(minute, prev, cur) / 1440.0`;
  - `CreatedAt` would be a `datetime2` column;
  - the `WINDOW` clause needs SQL Server 2022 or newer.
- **VS Code:** the SQL Server extension may underline the `WINDOW` clause and `julianday`. These are dialect warnings: both scripts run without errors in SQLite.

## Notes

- The quotes and timestamps are sample data. The attributions are not verified sources, and the dates are not real creation times.
- Grouping by `Author` text treats different spellings of a name as different authors, as in Piece 1.
- On a large table, an index on `(Author, CreatedAt, Id)` matches the window's partition and order.
