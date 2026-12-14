# Day 7 – Piece 1: Joins and CTEs at Depth

## Objective

Write **one SQL statement** that returns each author with:

1. their quote count;
2. their most recent quote.

Rules: it must use a CTE, and it must not use a correlated subquery in the `SELECT` clause. The result shown is the actual top 10 rows.

## Files

| File                              | Purpose                                                                                     |
| --------------------------------- | ------------------------------------------------------------------------------------------- |
| `schema-and-seed.sql`             | Creates the `Quotes` table (with `CreatedAt`) and inserts 31 sample quotes from 12 authors |
| `top-authors.sql`                 | **The solution**: two CTEs plus a JOIN, returning the top 10                                |
| `verify.sql`                      | Independent checks of the solution, including the timestamp tie-breaker                     |
| `evidences/01-top-10-results.txt` | Actual output of the seed script and the solution                                           |
| `evidences/02-verification.txt`   | Actual output of the checks                                                                 |
| `.gitignore`                      | Excludes `quotes-day7.db`, which is generated from the script                               |

## Why a new database

The existing Week 1 databases could not produce a meaningful top 10:

- `Day4/piece5/QuotesApi/quotes.db` has the newest schema but **0 quotes**.
- The Day 1 databases have at most **2 quotes from 2 authors**, with one quote each.
- SQL Server was only used through Testcontainers in the tests, so it is deleted after each run.

To leave earlier days untouched, I created a separate SQLite database, `quotes-day7.db`, with the `Quotes` schema and new sample data.

## Schema

The first four columns copy the Quotes API schema (`Day5/piece2/QuotesApi` migrations). `CreatedAt` is a **practice-only addition**:

```sql
CREATE TABLE "Quotes" (
    "Id"              INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "Author"          TEXT    NOT NULL,
    "Text"            TEXT    NOT NULL,
    "CreatedByUserId" TEXT    NULL,
    "CreatedAt"       TEXT    NOT NULL
);
```

- **Author is a column, not a table.** There is no `Authors` table, so authors are grouped by the `Author` text value.
- **`CreatedAt` does not exist in the Quotes API.** The API only has `CreatedByUserId`, which records *who* created a quote, not *when*. In the API this column would be added by an EF Core migration, as a `DateTimeOffset`. Here it exists only in the Day 7 practice table, and the API and its databases are unchanged.
- **Storage:** SQLite has no date type, so `CreatedAt` is ISO-8601 UTC text, for example `2026-11-10 10:00:00`. In this fixed format, comparing the text sorts dates correctly, and `julianday()` can read it.

## Sample timestamps and "most recent"

**"Most recent" means the latest `CreatedAt`. `Id DESC` breaks ties when an author has two quotes with the same timestamp.**

The timestamps are **invented sample data**, chosen to be realistic and checkable:

- **Chronological:** a higher `Id` never has an earlier `CreatedAt`. The dates run from 2026-01-05 to 2026-11-10.
- **Varied gaps:**
  - consecutive quotes are about 7 hours to 21.5 days apart;
  - an author's consecutive quotes are 0 (the tie below) to about 193 days apart;
  - the shortest non-zero gap is Mark Twain's Ids 22 and 23, about 7.4 hours apart on the same day.
- **One deliberate tie:** Albert Einstein's Ids 30 and 31 share `2026-11-10 10:00:00`, as if they were imported in one batch.
  - Ordering by `CreatedAt DESC` alone could pick either one.
  - `Id DESC` makes the choice fixed: Id 31, "The important thing is not to stop questioning."

**How this differs from the first version:**

- The first version had no timestamp, so the highest `Id` stood in for "most recent". Ids only describe insert order, and they would be wrong if rows were imported with explicit Ids. Using `CreatedAt` removes that weakness.
- To make a same-author tie possible without breaking the chronological order, two quotes swapped positions:
  - Einstein's "Try not to become a man of success…" moved from Id 23 to Id 30;
  - Mark Twain's "The man who does not read…" moved from Id 30 to Id 23.
- The quotes, authors and counts are otherwise unchanged. Because of the swap, Mark Twain's latest quote now has Id 23 instead of 30; it is the same quote.

## Solution (`top-authors.sql`)

```sql
WITH RankedQuotes AS (
    -- Rank every author's quotes, newest first (latest CreatedAt, then highest Id).
    SELECT
        "Id",
        "Author",
        "Text",
        "CreatedAt",
        ROW_NUMBER() OVER (
            PARTITION BY "Author"
            ORDER BY "CreatedAt" DESC, "Id" DESC
        ) AS "RowNum"
    FROM "Quotes"
),
AuthorCounts AS (
    -- One row per author with their total number of quotes.
    SELECT
        "Author",
        COUNT(*) AS "QuoteCount"
    FROM "Quotes"
    GROUP BY "Author"
)
SELECT
    ac."Author",
    ac."QuoteCount",
    rq."Id"        AS "LatestQuoteId",
    rq."CreatedAt" AS "LatestCreatedAt",
    rq."Text"      AS "LatestQuote"
FROM AuthorCounts AS ac
JOIN RankedQuotes AS rq
    ON  rq."Author" = ac."Author"
    AND rq."RowNum" = 1
ORDER BY
    ac."QuoteCount" DESC,
    ac."Author"     ASC
LIMIT 10;
```

### How it works

1. **`RankedQuotes` (window function).**
   - `ROW_NUMBER() OVER (PARTITION BY Author ORDER BY CreatedAt DESC, Id DESC)` numbers each author's quotes separately. Number 1 goes to the latest `CreatedAt`, or to the higher `Id` when two timestamps are equal.
   - `PARTITION BY` restarts the numbering for every author.
   - Unlike `GROUP BY`, a window function keeps every row, so the quote's `Text` and `CreatedAt` are still available.
   - `ROW_NUMBER()` always gives exactly one row number 1 per author. `RANK()` would give *both* tied rows rank 1 if the tie-breaker were missing.
2. **`AuthorCounts` (aggregate).** `GROUP BY Author` with `COUNT(*)` collapses the table to one row per author with their total.
3. **JOIN.**
   - Joining on `Author` with `RowNum = 1` keeps exactly one ranked row per author, their latest quote.
   - Every author appears in both CTEs, so an inner `JOIN` loses nobody.
4. **Ordering.**
   - `QuoteCount DESC` puts the authors with the most quotes first.
   - `Author ASC` breaks ties (for example the five authors with 2 quotes), so the result is the same on every run.
   - `LIMIT 10` keeps the top 10.

### Why no correlated subquery

A correlated subquery in the `SELECT` list would look like this:

```sql
SELECT Author,
       (SELECT Text FROM Quotes q2 WHERE q2.Author = q1.Author
        ORDER BY CreatedAt DESC, Id DESC LIMIT 1)
FROM ...
```

It runs once for **every outer row**. The CTE version reads the table once for the window function and once for the aggregate, then joins the two sets.

### Why a CTE is appropriate

- **Readability:** each step has a name (`RankedQuotes`, `AuthorCounts`), and the query reads from top to bottom like the steps of the problem.
- **Filtering a window result:** a window function cannot be filtered in the `WHERE` clause of its own `SELECT`, because the window is calculated after `WHERE`. The CTE first calculates `RowNum`, then the outer query can filter on `RowNum = 1`.
- **Separation:** the two jobs, "latest quote" and "count", are independent, and each CTE does one of them.
- **Still one statement:** the CTEs exist only while this query runs.

## Actual result (top 10)

From `evidences/01-top-10-results.txt` (SQLite 3.49.1):

| Author          | QuoteCount | LatestQuoteId | LatestCreatedAt     | LatestQuote                                                                                                         |
| --------------- | ---------- | ------------- | ------------------- | ------------------------------------------------------------------------------------------------------------------- |
| Albert Einstein | 5          | 31            | 2026-11-10 10:00:00 | The important thing is not to stop questioning.                                                                     |
| Mark Twain      | 4          | 23            | 2026-07-16 16:30:00 | The man who does not read has no advantage over the man who cannot read.                                            |
| Maya Angelou    | 4          | 28            | 2026-10-14 11:30:00 | We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty. |
| Confucius       | 3          | 26            | 2026-09-09 09:20:00 | Our greatest glory is not in never falling, but in rising every time we fall.                                       |
| Oscar Wilde     | 3          | 29            | 2026-10-27 18:15:00 | To live is the rarest thing in the world. Most people exist, that is all.                                           |
| Abraham Lincoln | 2          | 27            | 2026-09-30 15:00:00 | I am a slow walker, but I never walk back.                                                                          |
| Mahatma Gandhi  | 2          | 25            | 2026-08-22 13:45:00 | The weak can never forgive. Forgiveness is the attribute of the strong.                                             |
| Marie Curie     | 2          | 24            | 2026-08-04 10:10:00 | Be less curious about people and more curious about ideas.                                                          |
| Nelson Mandela  | 2          | 19            | 2026-06-11 11:20:00 | Education is the most powerful weapon which you can use to change the world.                                        |
| Steve Jobs      | 2          | 21            | 2026-07-15 17:55:00 | Design is not just what it looks like and feels like. Design is how it works.                                       |

- **Einstein's row shows the tie-breaker:** Ids 30 and 31 have the same `CreatedAt`, and Id 31 is selected.
- **Outside the top 10:** Benjamin Franklin and Lao Tzu (1 quote each) are ranks 11 and 12. The 10th row has 2 quotes and the 11th has 1, so the top-10 boundary does not depend on the tie-break.

## Why a CTE over a correlated subquery?

The CTEs calculate each author's quote count and rank their quotes in a set-based manner, then join the results. This avoids repeating a correlated lookup for every author and makes the query easier to read, maintain and extend.

## Verification

From both evidence files:

- `evidences/01-top-10-results.txt`: the query runs and returns 10 rows;
- `evidences/02-verification.txt`: totals, timestamp quality, per-author counts, the tie-breaker and the independent comparisons.

| Check                                                                                              | Result                                                                      |
| -------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------- |
| The query runs without errors                                                                      | Yes                                                                         |
| Number of rows returned                                                                            | **10**                                                                      |
| Totals in the table                                                                                | 31 quotes, 12 authors                                                       |
| Invalid or missing `CreatedAt` values                                                              | **0**                                                                       |
| Timestamps out of order (a later Id with an earlier `CreatedAt`)                                   | **0**                                                                       |
| Counts and latest timestamp per author                                                             | Correct for all 12 (for example Einstein: Ids 1,7,15,30,31, count 5)        |
| Same-author timestamp ties                                                                         | 1: Albert Einstein, Ids 30 and 31 at `2026-11-10 10:00:00`                  |
| Row selected for the tie                                                                           | **Id 31**, the higher Id, as `Id DESC` requires                             |
| Same result by `GROUP BY` only (latest `CreatedAt`, then highest Id among rows at that time)       | **0 mismatches** in both directions (`EXCEPT`)                              |
| Same result as the original "highest Id" rule                                                      | **0 mismatches** in both directions, as expected for chronological sample data |

## How to run

The SQLite command-line tool (`sqlite3`) was not installed on this machine. I ran the scripts with a small .NET program that uses `Microsoft.Data.Sqlite` (SQLite 3.49.1). It runs each file and prints every result set as a table. With `sqlite3`, the equivalent is:

```powershell
cd Day7\piece1
Remove-Item quotes-day7.db -ErrorAction SilentlyContinue
Get-Content schema-and-seed.sql -Raw | sqlite3 quotes-day7.db
Get-Content top-authors.sql -Raw | sqlite3 -header -column quotes-day7.db
Get-Content verify.sql -Raw | sqlite3 -header -column quotes-day7.db
```

**SQL Server:** the same query works, with two changes:
- `LIMIT 10` becomes `SELECT TOP (10) ...` or `OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY`;
- `CreatedAt` would be a `datetime2` or `datetimeoffset` column instead of text.

VS Code's SQL Server extension underlines `LIMIT` and other SQLite-only syntax. These are dialect warnings: the scripts run without errors in SQLite.

## Notes

- The quotes are popular sample data; the attributions are not checked against sources.
- Grouping by text treats `"Mark Twain"` and `"mark twain "` as different authors. A real Authors table with a foreign key, or normalised names, would avoid this.
- On a large table, an index on `(Author, CreatedAt DESC, Id DESC)` would support the partitioned ranking.
