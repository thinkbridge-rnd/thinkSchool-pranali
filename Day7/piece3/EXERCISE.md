# Day 7 – Piece 3: SQL Set Operations

## Objective

Answer three business questions with `UNION`, `INTERSECT` and `EXCEPT`:

1. Authors with quotes but no tags.
2. Authors present in both the `classic` and `modern` sets.
3. The combined distinct tag list across two categories.

## Files

| File                            | Purpose                                                                         |
| ------------------------------- | ------------------------------------------------------------------------------- |
| `tags-and-categories.sql`       | Adds `Tags`, `QuoteTags`, `Categories`, `QuoteCategories` and their sample data |
| `set-operations.sql`            | **The solution**: Q1 `EXCEPT`, Q2 `INTERSECT`, Q3 `UNION`                       |
| `verify.sql`                    | Independent checks of all three answers and of the data                         |
| `evidences/01-results.txt`      | Actual output of the build and the three queries                                |
| `evidences/02-verification.txt` | Actual output of the checks, the foreign-key test and the Piece 1 hashes        |
| `.gitignore`                    | Excludes `quotes-day7-piece3.db`, which is generated from the scripts           |

## Database: Piece 1 data, plus tags and categories

The Piece 1 data has no tags or categories, so Piece 3 needs new tables. To keep Piece 1 unchanged, Piece 3 builds a **separate** database, `quotes-day7-piece3.db`, from two scripts:

1. `../piece1/schema-and-seed.sql`, Piece 1's committed seed script, **unchanged**: the `Quotes` table with 31 quotes from 12 authors.
2. `tags-and-categories.sql`: the four new tables and their data.

**How this reuses the data without copying it:**

- The quote data is reused as it is, not copied into a new script.
- The new tables can have **real, enforced foreign keys** to `Quotes`. That isn't possible across two separate database files.
- The Piece 1 files and database were only read. Their SHA-256 hashes were identical before and after the build (see the evidence).

**The data is sample data.** Tags, categories and `CreatedAt` exist only in the Day 7 practice databases, not in the Quotes API.

### Schema and relationships

```
Quotes ─┬─< QuoteTags >──────── Tags
        └─< QuoteCategories >── Categories
```

| Table             | Columns                                                        | Keys and constraints                                                                          |
| ----------------- | -------------------------------------------------------------- | --------------------------------------------------------------------------------------------- |
| `Quotes`          | `Id`, `Author`, `Text`, `CreatedByUserId`, `CreatedAt`         | From Piece 1; `Id` is the primary key                                                         |
| `Tags`            | `Id`, `Name`                                                   | PK `Id`; `Name` **UNIQUE**                                                                    |
| `QuoteTags`       | `QuoteId`, `TagId`                                             | PK (`QuoteId`, `TagId`); FKs to `Quotes` and `Tags` (`ON DELETE CASCADE`); index on `TagId`   |
| `Categories`      | `Id`, `Name`                                                   | PK `Id`; `Name` **UNIQUE**                                                                    |
| `QuoteCategories` | `QuoteId`, `CategoryId`                                        | PK (`QuoteId`, `CategoryId`); FKs to `Quotes` and `Categories` (`ON DELETE CASCADE`); index on `CategoryId` |

- **Many-to-many relationships:**
  - A quote can have many tags, and a tag can be on many quotes.
  - The same applies to categories.
  - The two-column primary key stops the same link from being added twice.
- **Categories are curated reading lists** (`classic`, `modern`, `inspirational`), not historical eras, so one author can be in both `classic` and `modern`.
  - `inspirational` exists to prove that Q2 and Q3 use only the two named lists.
- **Foreign-key enforcement:**
  - SQLite does **not** enforce foreign keys unless `PRAGMA foreign_keys = ON` is set for the connection. Both `tags-and-categories.sql` and `verify.sql` set it.
  - A test on a throwaway copy tried to link a non-existent quote (999). SQLite rejected it with `FOREIGN KEY constraint failed`.

### Sample data and the edge cases it covers

| Table             | Rows | Notes                                                                          |
| ----------------- | ---- | ------------------------------------------------------------------------------ |
| `Tags`            | 9    | wisdom, learning, change, courage, life, success, design, persistence, humour |
| `QuoteTags`       | 38   | Every quote except Ids 13, 18 and 22 has at least one tag                      |
| `Categories`      | 3    | classic, modern, inspirational                                                 |
| `QuoteCategories` | 20   | 8 classic, 6 modern, 6 inspirational                                           |

The edge cases built into the data:

- **Q1:** Benjamin Franklin (Id 18) and Lao Tzu (Id 13) have **no tagged quotes**. Mark Twain has one untagged quote (Id 22) but three tagged ones, so he must **not** appear in the answer: the question is about authors, not individual quotes.
- **Q2:**
  - Einstein, Twain and Angelou have quotes in both `classic` and `modern`.
  - Confucius is in `classic` and `inspirational` only, so he must be excluded.
  - Several authors are in only one list.
- **Q3:**
  - *wisdom*, *learning*, *life* and *success* are used in **both** lists, so `UNION` has duplicates to remove.
  - *courage* appears only on other quotes, and *humour* on none, so neither may appear.

**The expected answers were written into the comments of `tags-and-categories.sql` before the queries were run.**

## Solution (`set-operations.sql`)

### Q1 — Authors with quotes but no tags (`EXCEPT`)

```sql
SELECT q."Author"
FROM "Quotes" AS q
EXCEPT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
ORDER BY "Author";
```

`EXCEPT` returns the rows of the first query that are **not** in the second: every author, minus the authors with at least one tagged quote.

| Author            |
| ----------------- |
| Benjamin Franklin |
| Lao Tzu           |

### Q2 — Authors in both `classic` and `modern` (`INTERSECT`)

```sql
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
INTERSECT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Author";
```

`INTERSECT` returns only the rows found in **both** queries: authors with a `classic` quote who also have a `modern` quote.

| Author          |
| --------------- |
| Albert Einstein |
| Mark Twain      |
| Maya Angelou    |

### Q3 — Combined distinct tag list across `classic` and `modern` (`UNION`)

```sql
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
UNION
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Tag";
```

`UNION` combines both lists and **removes duplicates**.

- Classic quotes use 5 distinct tags (10 tag rows), and modern quotes use 6 (8 tag rows).
- 4 tags are used in both lists.
- So the combined list has 5 + 6 − 4 = **7** tags.

| Tag         |
| ----------- |
| change      |
| design      |
| learning    |
| life        |
| persistence |
| success     |
| wisdom      |

## Why each set operator fits

| Question | Operator    | Why                                                                                       |
| -------- | ----------- | ----------------------------------------------------------------------------------------- |
| Q1       | `EXCEPT`    | "In set A but not in set B": all authors, minus tagged authors                            |
| Q2       | `INTERSECT` | "In both sets": classic authors that are also modern authors                              |
| Q3       | `UNION`     | "In either set, listed once": tags from both lists, duplicates removed                    |

**Rules that apply to all three operators:**

- **Matching columns:** both queries must return the same number of columns, with compatible types. The result takes its column names from the **first** query.
- **Distinct rows:** `UNION`, `INTERSECT` and `EXCEPT` return distinct rows. `UNION ALL` keeps duplicates. SQLite does not support `INTERSECT ALL` or `EXCEPT ALL`.
- **One `ORDER BY` at the end:** it sorts the whole combined result, so it must use the result's column names.
- **NULL handling:** set operators treat two `NULL`s as equal. `NOT IN` behaves differently: if its list contains a `NULL`, it returns no rows. That makes `EXCEPT` a safe way to write "not in" logic.

## Verification

From `evidences/01-results.txt` (the three answers) and `evidences/02-verification.txt` (the checks):

| #  | Check                                                                                  | Result |
| -- | -------------------------------------------------------------------------------------- | ------ |
| 1  | Row counts                                                                              | 31 quotes, 12 authors, 9 tags, 38 quote-tag links, 3 categories, 20 quote-category links ✅ |
| 2  | Integrity                                                                               | Foreign keys enforced (1); **0** broken foreign keys (`pragma_foreign_key_check`); 0 duplicate links ✅ |
| 3a | Q1 edge cases: tagged and untagged quotes per author                                    | Franklin 0 / 1, Lao Tzu 0 / 1, **Twain 3 / 1** (correctly excluded) ✅ |
| 3b | Q1 by `LEFT JOIN … GROUP BY … HAVING COUNT(tag) = 0`, compared with the `EXCEPT` answer | 2 authors; **0 / 0** differences ✅ |
| 4a | Q2 membership per author (classic / modern / inspirational)                             | Only Einstein, Twain and Angelou have both classic and modern ✅ |
| 4b | Q2 by `GROUP BY … HAVING COUNT(DISTINCT category) = 2`, compared with `INTERSECT`       | 3 authors; **0 / 0** differences ✅ |
| 5  | Q3 by `SELECT DISTINCT … WHERE category IN ('classic', 'modern')`, compared with `UNION` | 7 tags; **0 / 0** differences ✅ |
| 6a | Q3 counting rule (combined = classic + modern − both)                                   | 5 + 6 − 4 = 7; rule holds ✅ |
| 6b | `UNION ALL` of the two distinct lists                                                   | 11 rows (vs 7 with `UNION`), matching 5 + 6 ✅ |
| 6c | Raw tag rows before de-duplication                                                      | 10 classic + 8 modern = 18 ✅ |
| 7  | No leaks from `inspirational` or unused tags                                            | courage 0, humour 0, Confucius in Q2 0 ✅ |
| –  | Foreign-key test (throwaway copy)                                                       | Link to quote 999 **rejected**: `FOREIGN KEY constraint failed` ✅ |
| –  | Piece 1 unchanged                                                                        | SHA-256 of `quotes-day7.db` and `schema-and-seed.sql` identical before and after ✅ |

The checks in 3b, 4b and 5 use a **different method** (joins, grouping, `DISTINCT`) to reach the same answer. They then compare it with the set-operator answer in both directions.

### SQLite issue found during verification

While writing check 6b, one form of the `UNION ALL` count returned a wrong number. The form was `COUNT(*)` over a `UNION ALL` of two CTE-based `SELECT DISTINCT` lists, written as a **scalar subquery inside a `SELECT` list**.

- **What happened:** it returned **18**, the raw row count, as if `DISTINCT` were ignored.
- **What should happen:** listing the same rows returns **11**, and the same `COUNT(*)` placed at the top level of the query also returns 11.
- **Scope:** this behaviour was observed in the SQLite 3.49.1 build used here. The solution queries don't use this shape.
- **Fix in `verify.sql`:** check 6b counts at the top level, and adds an `ExpectedFromParts` column (5 + 6, computed separately) that would show any recurrence.
- **Other counts:** the `EXCEPT`, `INTERSECT` and `UNION` counts all matched values computed by other methods.

## How to run

The SQLite command-line tool (`sqlite3`) was not installed on this machine. I ran the scripts with a small .NET program using `Microsoft.Data.Sqlite` (SQLite 3.49.1). The checks opened the database with `Mode=ReadOnly`. With `sqlite3`, the equivalent is:

```powershell
cd Day7\piece3
Remove-Item quotes-day7-piece3.db -ErrorAction SilentlyContinue
Get-Content ..\piece1\schema-and-seed.sql, tags-and-categories.sql -Raw | sqlite3 quotes-day7-piece3.db
Get-Content set-operations.sql -Raw | sqlite3 -header -column quotes-day7-piece3.db
Get-Content verify.sql -Raw | sqlite3 -readonly -header -column quotes-day7-piece3.db
```

- **Always rebuild from an empty file.** Piece 1's seed starts with `DROP TABLE IF EXISTS "Quotes"`, which would conflict with the link tables in an existing Piece 3 database.
- **SQL Server:** `UNION`, `INTERSECT` and `EXCEPT` work the same way.
- **VS Code:** the SQL Server extension may still underline SQLite-only syntax (for example `pragma_foreign_keys`). These are dialect warnings: the scripts run without errors in SQLite.

## Notes

- Grouping by `Author` text treats different spellings as different authors, as in Pieces 1 and 2. A real Authors table would avoid this.
- The quotes, tags and categories are sample data; attributions are not verified sources.
