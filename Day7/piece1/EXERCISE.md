# Day 7 – Piece 1: Joins and CTEs at Depth

## Objective

Write **one SQL statement** that returns each author with:

1. their quote count;
2. their most recent quote (its text and its `CreatedAt` timestamp).

Rules:

- it must use a CTE;
- it must not use a correlated subquery in the `SELECT` clause;
- it returns the top 10 authors, sorted by quote count and then by author name.

## Files

| File                              | Purpose                                                                               |
| --------------------------------- | ------------------------------------------------------------------------------------- |
| `seed.sql`                        | Inserts the 22 sample quotes (6 authors) into the real `Quotes` table                 |
| `top-authors.sql`                 | **The solution**: two CTEs and a JOIN, returning the top 10                           |
| `verify.sql`                      | Independent, read-only checks of the data and of the solution's output                |
| `evidences/01-top-10-results.txt` | Actual output of `top-authors.sql`                                                    |
| `evidences/02-verification.txt`   | Actual output of `verify.sql`                                                         |

## Database

The exercise runs against the **real Quotes API database**, `Day7/QuotesApi/quotes.db`.

- `Day7/QuotesApi` is a copy of the Day 5 API (`Day5/piece2/QuotesApi`), so Day 5 stays unchanged.
- The database is created by the API's EF Core migrations. `__EFMigrationsHistory` lists all 7, the last one being `20261214103016_AddQuoteCreatedAt`.
- That last migration was added for this exercise. The API had no creation time for quotes, and "most recent" needs one:
  - `Quote.CreatedAt` is a `DateTimeOffset`;
  - the POST endpoint sets it from the server clock (`IClock.UtcNow`), never from the request body;
  - quotes that already existed when the migration ran receive the fixed default `2026-12-14 00:00:00+00:00`.
- `quotes.db` is ignored by Git (`Day7/.gitignore`), like every local database in this repository.

### `Quotes` table

The actual definition stored in the database:

```sql
CREATE TABLE "Quotes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
    "Author" TEXT NOT NULL,
    "Text" TEXT NOT NULL
, "CreatedByUserId" TEXT NULL, "CreatedAt" TEXT NOT NULL DEFAULT '2026-12-14 00:00:00+00:00')
```

The last two columns appear on the final line because they were added later by `ALTER TABLE` migrations.

| Column            | Type (SQLite) | Meaning                                                                    |
| ----------------- | ------------- | -------------------------------------------------------------------------- |
| `Id`              | INTEGER       | Primary key, auto-increment                                                |
| `Author`          | TEXT          | Author name. There is no `Authors` table: authors are grouped by this text |
| `Text`            | TEXT          | The quote                                                                  |
| `CreatedByUserId` | TEXT, NULL    | User Id from the login token; NULL for the sample quotes                   |
| `CreatedAt`       | TEXT          | Creation time, UTC                                                         |

**How `CreatedAt` is stored.** SQLite has no date type, so EF Core stores the `DateTimeOffset` as text in the format `yyyy-MM-dd HH:mm:ss[.fraction]+00:00`. For example:

- `2026-11-28 18:45:00+00:00`;
- `2026-11-20 08:30:00.5+00:00`, where EF Core writes half a second as `.5`.

Every value is UTC, so comparing the text gives the same order as comparing the times. `verify.sql` checks this on every pair of rows (section 2: 0 order inversions), including the `.5` case.

### Sample data (`seed.sql`)

All application tables were empty, so `seed.sql` inserts 22 quotes. It writes to the `Quotes` table only.

- The Ids are explicit (1–22), so the expected results are fixed. Running the script a second time fails on the primary key instead of inserting duplicates.
- Every `CreatedAt` value is UTC and earlier than the migration default, so no sample quote can be mistaken for a back-filled row.
- `CreatedByUserId` is NULL on every sample quote.
- The data contains deliberate traps:

| Case                         | Data                                                                                         | What it proves                                       |
| ---------------------------- | -------------------------------------------------------------------------------------------- | ---------------------------------------------------- |
| Same-author timestamp tie    | Einstein Ids 5 and 6 share `2026-11-28 18:45:00+00:00`                                       | `Id DESC` must pick Id 6                             |
| Id order is not time order   | Twain's highest Id (11) is his **oldest** quote; his latest is Id 8                          | ordering by Id instead of `CreatedAt` would be wrong |
| One second apart             | Angelou Id 15 at `23:59:59`, Id 14 at `00:00:00` the next day                                | the later date wins even though Id 15 is higher      |
| Fractional seconds           | Confucius Id 17 at `08:30:00.5`, Id 18 at `08:30:00`                                         | text ordering handles EF Core's fraction format      |
| Same time, different authors | Marcus Aurelius Id 20 and Oscar Wilde Id 21 share `2026-11-25 12:00:00+00:00`                | each author is ranked separately                     |
| Equal counts                 | Marcus Aurelius and Oscar Wilde both have 2 quotes                                           | `Author ASC` is needed to fix their order            |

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

`LatestQuoteId` is not strictly required. It is included so the result can be checked by Id.

### How it works

#### 1. `RankedQuotes`: `ROW_NUMBER()` and `PARTITION BY` find the latest quote

```sql
ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt" DESC, "Id" DESC)
```

- `PARTITION BY "Author"` splits the rows into one group per author, and the numbering restarts at 1 in every group.
- `ORDER BY "CreatedAt" DESC` numbers each author's quotes newest first, so row number **1** is the latest quote.
- `ROW_NUMBER()` gives every row a different number, even when two timestamps are equal. Each author therefore has exactly one row number 1. `RANK()` would give two tied rows the same rank 1 if no tie-breaker were present.
- A window function, unlike `GROUP BY`, keeps every row. The quote's `Text` and `CreatedAt` are still available next to the row number.

#### 2. Why `CreatedAt DESC, Id DESC`

- `CreatedAt DESC` is the definition of "most recent".
- `Id DESC` is only a **tie-breaker**. If two of an author's quotes have exactly the same `CreatedAt`, the one inserted later (higher Id) wins.
  - In the data, Einstein's Ids 5 and 6 share `2026-11-28 18:45:00+00:00`, so Id 6 is selected.
  - Without `Id DESC`, SQLite could return either row, and the result could change between runs.
- `Id` alone would be wrong as "most recent": Ids only describe insert order. Twain's highest Id (11) is his oldest quote; his latest is Id 8.

#### 3. `AuthorCounts`: why `GROUP BY` and `COUNT()`

- `GROUP BY "Author"` collapses the table to one row per author, and `COUNT(*)` counts the rows in each group.
- The count is calculated in its **own** CTE, from all of the author's rows. It is never affected by which row is ranked first.

#### 4. The JOIN

- `JOIN RankedQuotes ... ON rq."Author" = ac."Author" AND rq."RowNum" = 1` matches every author's count with that author's row number 1. The result is exactly one row per author.
- Every author appears in both CTEs, because both read the same table, so the inner `JOIN` loses nobody.
- The filter `RowNum = 1` cannot go in the `WHERE` clause of the CTE that calculates it: window functions are calculated after `WHERE`. Calculating `RowNum` in a CTE first lets the outer query filter on it.

#### 5. `ORDER BY` and `LIMIT`

- `QuoteCount DESC` puts the authors with the most quotes first.
- `Author ASC` breaks ties between equal counts, so Marcus Aurelius (2) comes before Oscar Wilde (2) on every run.
- `LIMIT 10` keeps at most 10 rows. **The database has only 6 authors, so all 6 are returned.**

### Why a CTE instead of a correlated subquery

A correlated subquery in the `SELECT` list would look like this:

```sql
SELECT Author,
       (SELECT Text FROM Quotes q2 WHERE q2.Author = q1.Author
        ORDER BY CreatedAt DESC, Id DESC LIMIT 1)
FROM ...
```

- It runs once for **every outer row**, and it needs a second correlated subquery for the timestamp.
- The CTE version reads the table once for the ranking and once for the counts, then joins two sets.
- Each step has a name (`RankedQuotes`, `AuthorCounts`), and the query reads from top to bottom like the steps of the problem.
- It is still one statement: the CTEs exist only while the query runs.

## Actual result

From `evidences/01-top-10-results.txt` (SQLite 3.49.1):

| Author          | QuoteCount | LatestQuoteId | LatestCreatedAt             | LatestQuote                                                             |
| --------------- | ---------- | ------------- | --------------------------- | ----------------------------------------------------------------------- |
| Albert Einstein | 6          | 6             | 2026-11-28 18:45:00+00:00   | Weakness of attitude becomes weakness of character.                     |
| Mark Twain      | 5          | 8             | 2026-12-05 16:20:00+00:00   | If you tell the truth, you don't have to remember anything.             |
| Maya Angelou    | 4          | 14            | 2026-12-01 00:00:00+00:00   | You will face many defeats in life, but never let yourself be defeated. |
| Confucius       | 3          | 17            | 2026-11-20 08:30:00.5+00:00 | Real knowledge is to know the extent of one's ignorance.                |
| Marcus Aurelius | 2          | 20            | 2026-11-25 12:00:00+00:00   | Waste no more time arguing about what a good man should be. Be one.     |
| Oscar Wilde     | 2          | 21            | 2026-11-25 12:00:00+00:00   | To love oneself is the beginning of a lifelong romance.                 |

- **6 rows, not 10:** only 6 authors exist in the database.
- **Einstein:** Id 6 wins the tie with Id 5.
- **Mark Twain:** Id 8 is selected, not his highest Id, 11.
- **Maya Angelou:** Id 14 is selected, not Id 15, which is one second earlier.
- **Confucius:** Id 17 at `08:30:00.5` is selected, not Id 18 at `08:30:00`.
- **Marcus Aurelius and Oscar Wilde:** both have 2 quotes, so they are ordered by name.

These are exactly the values worked out from `seed.sql` before the query was run.

## Verification (`verify.sql`)

`verify.sql` is read-only: every statement is a `SELECT` or a read-only `PRAGMA`. Its expected values come from `seed.sql`, not from the query's output. The actual output is in `evidences/02-verification.txt`.

| Section | Check                                                                                            | Result                                                                    |
| ------- | ------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------- |
| 1       | Right database: migrations and the `CreatedAt` column                                           | 7 migrations, latest `AddQuoteCreatedAt`; `CreatedAt` TEXT, NOT NULL      |
| 2       | Data quality                                                                                     | 22 quotes, 6 authors, 22 NULL owners, 0 unparseable, 0 non-UTC            |
| 2       | Text order equals time order (every pair of rows)                                                | **0** inversions                                                          |
| 3       | Quote counts per author, against `seed.sql`                                                      | 6 of 6 match                                                              |
| 4       | Latest quote per author **without** a window function (`GROUP BY` + `MAX`, then the highest Id) | 6 of 6 match                                                              |
| 5a      | Same-author timestamp ties                                                                       | One: Einstein, Ids 5 and 6                                                |
| 5b      | Einstein's ranking                                                                               | Id 6 → 1, Id 5 → 2, Id 4 → 3                                              |
| 5c      | Latest by time compared with highest Id                                                          | Different for Confucius, Twain, Angelou and Wilde, as designed            |
| 5d      | Confucius 17 vs 18                                                                               | Later as text and as time; difference 0.5 seconds                         |
| 6a      | Final output, row by row: position, author, count, Id, timestamp                                 | 6 of 6 match                                                              |
| 6b      | Final output: one row per author, and the right text for each Id                                 | 6 rows, 6 authors, 0 text mismatches                                      |

Section 6 contains a copy of the `top-authors.sql` statement. The two must be kept identical.

## How to run

The SQLite command-line tool (`sqlite3`) is **not installed** on this machine. The steps below are the ones actually used.

**1. Make a copy of the database (PowerShell, from the repository root).**

The live database uses WAL mode: opening it, even read-only, creates `quotes.db-wal` and `quotes.db-shm` next to it. The checks therefore run on a byte-identical copy:

```powershell
$copy = "$env:TEMP\day7-piece1\quotes.db"
New-Item -ItemType Directory -Force (Split-Path $copy) | Out-Null
Copy-Item Day7\QuotesApi\quotes.db $copy -Force
(Get-FileHash Day7\QuotesApi\quotes.db).Hash
(Get-FileHash $copy).Hash
```

The two hashes must be equal; both were `9C8FD9D0…F87267`. `quotes.db-wal` was 0 bytes, so `quotes.db` alone held all the data. (The evidence run used the same commands with a different temporary folder.)

**2. Run the SQL files on the copy.**

- The scripts were run with a small .NET console program that uses `Microsoft.Data.Sqlite` (SQLite 3.49.1). It opens the copy read-only (`Mode=ReadOnly`), runs each file, and prints every result set as a table. That program is a local helper and is not part of this repository.
- Any SQLite client can run the files instead: open the copy, then run `top-authors.sql` and then `verify.sql`.
- Compare the output with the two evidence files.

**`seed.sql` was run once, on the live database**, when the `Quotes` table was empty. Do not run it again: it would fail on the primary key, by design.

**VS Code warnings.** The SQL Server extension (`ms-mssql.mssql`) underlines `LIMIT` and other SQLite-only syntax. These are dialect warnings: the scripts run without errors in SQLite.

**SQL Server.** The same query works with two changes:

- `LIMIT 10` becomes `SELECT TOP (10) ...` or `OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY`;
- `CreatedAt` is a `datetimeoffset` column (the API's SQL Server migration).

## Notes

- **Author names are compared as text.** `"Mark Twain"` and `"mark twain "` would count as two different authors. A real `Authors` table with a foreign key, or normalised names, would avoid this.
- **No index on `Author` or `CreatedAt`.** That is fine for 22 rows. On a large table, an index on `(Author, CreatedAt DESC, Id DESC)` would support the ranking.
- **EF Core and SQLite.** EF Core cannot translate LINQ that sorts or compares `DateTimeOffset` on SQLite. This exercise uses plain SQL, so it is not affected, but an API endpoint such as "latest quotes" would need to handle it.
- **The sample quotes** are well-known and commonly attributed to these authors; the attributions were not checked against original sources.

## Interview questions

**Why use `ROW_NUMBER()` and not `MAX(CreatedAt)`?**
`MAX` returns only the timestamp. To get the quote's text, the table would have to be joined back on author and timestamp. That join returns **two** rows when two quotes share the latest timestamp, as Einstein's do. `ROW_NUMBER()` with a tie-breaker always returns exactly one row.

**What is the difference between `ROW_NUMBER()`, `RANK()` and `DENSE_RANK()`?**
For tied values, `ROW_NUMBER()` still gives different numbers (1, 2). `RANK()` gives the same rank and then skips (1, 1, 3). `DENSE_RANK()` gives the same rank without skipping (1, 1, 2).

**Why can't you write `WHERE ROW_NUMBER() OVER (...) = 1`?**
Window functions are calculated after `WHERE`, so `WHERE` cannot see them. The row number has to be calculated first, in a CTE or a subquery, and filtered outside.

**Why is ordering by `Id` not the same as "most recent"?**
`Id` shows insert order, not creation time. Imports, explicit Ids or back-filled rows break the link. In this data, Twain's highest Id is his oldest quote.

**Why is the result deterministic?**
Every ordering has a unique final key. Inside an author, `Id` breaks timestamp ties. In the result, `Author` breaks quote-count ties.

**Is a CTE faster than a subquery?**
Not necessarily. In SQLite a CTE that is used once is usually expanded into the main query like a subquery. Its main benefit is readability: each step is named and can be checked on its own.
