# Day 7 – Piece 1: Joins and CTEs at Depth

## Objective

Write **one SQL statement** that returns each author with:

1. their quote count;
2. their most recent quote.

Rules: it must use a CTE, and it must not use a correlated subquery in the `SELECT` clause. The result shown is the actual top 10 rows.

## Files

| File                              | Purpose                                                                 |
| --------------------------------- | ----------------------------------------------------------------------- |
| `schema-and-seed.sql`             | Creates the `Quotes` table and inserts 31 sample quotes from 12 authors |
| `top-authors.sql`                 | **The solution**: two CTEs plus a JOIN, returning the top 10            |
| `verify.sql`                      | Independent checks of the solution                                      |
| `evidences/01-top-10-results.txt` | Actual output of the seed script and the solution                       |
| `evidences/02-verification.txt`   | Actual output of the checks                                             |
| `.gitignore`                      | Excludes `quotes-day7.db`, which is generated from the script           |

## Why a new database

The existing Week 1 databases could not produce a meaningful top 10:

- `Day4/piece5/QuotesApi/quotes.db` has the newest schema but **0 quotes**.
- The Day 1 databases have at most **2 quotes from 2 authors**, with one quote each.
- SQL Server was only used through Testcontainers in the tests, so it is deleted after each run.

To leave earlier days untouched, I created a separate SQLite database, `quotes-day7.db`, with the same `Quotes` schema and new sample data.

## Schema

The table copies the Quotes API schema (`Day5/piece2/QuotesApi` migrations):

```sql
CREATE TABLE "Quotes" (
    "Id"              INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "Author"          TEXT    NOT NULL,
    "Text"            TEXT    NOT NULL,
    "CreatedByUserId" TEXT    NULL
);
```

- **Author is a column, not a table.** There is no `Authors` table, so authors are grouped by the `Author` text value.
- **There is no created-at column.** `CreatedByUserId` records _who_ created a quote, not _when_.

## Assumption: highest Id = most recent

`Id` is an `AUTOINCREMENT` key, so each new row gets a higher `Id` than every earlier row. **The quote with the highest `Id` for an author is therefore treated as their most recently inserted quote.** This is a proxy, not a timestamp:

- it describes _insert_ order, not when the quote was said or written;
- it would break if rows were imported with explicit `Id` values or copied between databases.

A real `CreatedAt` column would make "most recent" exact.

The sample rows are inserted in mixed order, so the highest `Id` for an author is not always near the end of the file. Albert Einstein's quotes, for example, have Ids 1, 7, 15, 23 and 31.

## Solution (`top-authors.sql`)

```sql
WITH RankedQuotes AS (
    -- Rank every author's quotes, newest (highest Id) first.
    SELECT
        "Id",
        "Author",
        "Text",
        ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "Id" DESC) AS "RowNum"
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
    rq."Id"   AS "LatestQuoteId",
    rq."Text" AS "LatestQuote"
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
   - `ROW_NUMBER() OVER (PARTITION BY Author ORDER BY Id DESC)` numbers each author's quotes separately, starting at 1 for the highest `Id`.
   - `PARTITION BY` restarts the numbering for every author.
   - Unlike `GROUP BY`, a window function keeps every row, so the quote's `Text` is still available.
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
       (SELECT Text FROM Quotes q2 WHERE q2.Author = q1.Author ORDER BY Id DESC LIMIT 1)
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

| Author          | QuoteCount | LatestQuoteId | LatestQuote                                                                                                         |
| --------------- | ---------- | ------------- | ------------------------------------------------------------------------------------------------------------------- |
| Albert Einstein | 5          | 31            | The important thing is not to stop questioning.                                                                     |
| Mark Twain      | 4          | 30            | The man who does not read has no advantage over the man who cannot read.                                            |
| Maya Angelou    | 4          | 28            | We delight in the beauty of the butterfly, but rarely admit the changes it has gone through to achieve that beauty. |
| Confucius       | 3          | 26            | Our greatest glory is not in never falling, but in rising every time we fall.                                       |
| Oscar Wilde     | 3          | 29            | To live is the rarest thing in the world. Most people exist, that is all.                                           |
| Abraham Lincoln | 2          | 27            | I am a slow walker, but I never walk back.                                                                          |
| Mahatma Gandhi  | 2          | 25            | The weak can never forgive. Forgiveness is the attribute of the strong.                                             |
| Marie Curie     | 2          | 24            | Be less curious about people and more curious about ideas.                                                          |
| Nelson Mandela  | 2          | 19            | Education is the most powerful weapon which you can use to change the world.                                        |
| Steve Jobs      | 2          | 21            | Design is not just what it looks like and feels like. Design is how it works.                                       |

Benjamin Franklin and Lao Tzu (1 quote each) are ranks 11 and 12, so they fall outside the top 10. The 10th row has 2 quotes and the 11th has 1, so the top-10 boundary does not depend on the tie-break.

## Why a CTE over a correlated subquery?

The CTEs calculate each author's quote count and rank their quotes in a set-based manner, then join the results. This avoids repeating a correlated lookup for every author and makes the query easier to read, maintain and extend.

## Verification

From both evidence files:

- `evidences/01-top-10-results.txt`: the query runs and returns 10 rows;
- `evidences/02-verification.txt`: totals, per-author counts and the independent comparison.

| Check                                                                                                             | Result                                                              |
| ----------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------- |
| The query runs without errors                                                                                     | Yes                                                                 |
| Number of rows returned                                                                                           | **10**                                                              |
| Totals in the table                                                                                               | 31 quotes, 12 authors                                               |
| Counts match a plain `GROUP BY` per author                                                                        | Yes (for example Einstein, Ids 1,7,15,23,31: count 5, latest Id 31) |
| Latest quote matches the author's `MAX(Id)`                                                                       | Yes, for all 12 authors                                             |
| Same result by a different method (`GROUP BY` + `MAX(Id)` joined back), compared with `EXCEPT` in both directions | **0 mismatches**                                                    |

## How to run

The SQLite command-line tool (`sqlite3`) was not installed on this machine. I ran the scripts with a small .NET program that uses `Microsoft.Data.Sqlite` (SQLite 3.49.1). It runs each file and prints every result set as a table. With `sqlite3`, the equivalent is:

```powershell
cd Day7\piece1
Remove-Item quotes-day7.db -ErrorAction SilentlyContinue
Get-Content schema-and-seed.sql -Raw | sqlite3 quotes-day7.db
Get-Content top-authors.sql -Raw | sqlite3 -header -column quotes-day7.db
Get-Content verify.sql -Raw | sqlite3 -header -column quotes-day7.db
```

**SQL Server:** the same query works, except that `LIMIT 10` becomes `SELECT TOP (10) ...` or `OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY`.

## Notes

- The quotes are popular sample data; the attributions are not checked against sources.
- Grouping by text treats `"Mark Twain"` and `"mark twain "` as different authors. A real Authors table with a foreign key, or normalised names, would avoid this.
- On a large table, an index on `(Author, Id)` would support both the partitioned ranking and the grouping.
