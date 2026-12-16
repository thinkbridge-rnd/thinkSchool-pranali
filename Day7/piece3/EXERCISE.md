# Day 7 – Piece 3: Set Operations

## Objective

Answer three questions with SQL set operators:

1. **`EXCEPT`:** which authors have quotes but **no tagged quote**?
2. **`INTERSECT`:** which authors have quotes in **both** the `classic` and the `modern` category?
3. **`UNION`:** what is the **combined, distinct list of tags** used on `classic` quotes and on `modern` quotes?

## Files

| File                            | Purpose                                                                                                       |
| ------------------------------- | ------------------------------------------------------------------------------------------------------------- |
| `tags-and-categories.sql`       | Creates the four exercise tables (`Tags`, `Categories`, `QuoteTags`, `QuoteCategories`) and their sample data |
| `set-operations.sql`            | **The solution**: the three queries (`EXCEPT`, `INTERSECT`, `UNION`)                                          |
| `verify.sql`                    | Independent, read-only checks of the data, the constraints and all three answers                              |
| `evidences/01-results.txt`      | Actual output of `set-operations.sql`                                                                         |
| `evidences/02-verification.txt` | Actual output of `verify.sql`, plus the constraint tests                                                      |

## Database

- The quotes are the **22 quotes from 6 authors** already in the Quotes API database, `Day7/QuotesApi/quotes.db`, inserted by `Day7/piece1/seed.sql`. Piece 3 does not insert, update or delete any quote.
- The Quotes API has no tags or categories, so `tags-and-categories.sql` adds four tables.

### Four SQL-only exercise tables, outside the EF model

`Tags`, `Categories`, `QuoteTags` and `QuoteCategories` are **plain SQL tables created only for this exercise**:

- they have **no EF Core entity classes and no migration**, and the API never reads them;
- the API still starts normally, because EF Core only checks `__EFMigrationsHistory`, not the full schema;
- a future EF migration that creates tables with the same names would fail.

This was a deliberate choice: the exercise is about SQL, and the API, its entities and its migrations stay unchanged.

### Where the scripts were run

- All results in this document come from a **byte-identical copy** of `Day7/QuotesApi/quotes.db` (SHA-256 `9C8FD9D0…F87267`). `tags-and-categories.sql` was run on that copy.
- **The live `Day7/QuotesApi/quotes.db` does not contain the Piece 3 tables.** Its SHA-256 was the same before and after every run.

## Tables, relationships and constraints

```
Quotes (existing, 22 rows)          Tags (9)              Categories (3)
   Id ◄──────────┐                   Id ◄──┐               Id ◄──┐
                 │                         │                     │
            QuoteTags (22)                 │      QuoteCategories (15)
            QuoteId ─────────► Quotes.Id   │      QuoteId ────► Quotes.Id
            TagId ─────────────────────────┘      CategoryId ───┘
```

- **Many-to-many relationships:**
  - a quote can have many tags, and a tag many quotes (`QuoteTags`);
  - a quote can be in many categories, and a category can hold many quotes (`QuoteCategories`). Quote 9 is in two categories.
- **Primary keys:**
  - `Tags.Id` and `Categories.Id`;
  - the link tables use **composite keys**, `(QuoteId, TagId)` and `(QuoteId, CategoryId)`, so the same pair can't be stored twice.
- **Unique names:** `Tags.Name` and `Categories.Name` are `UNIQUE` with `COLLATE NOCASE`, so `wisdom` and `Wisdom` can't both exist. A `CHECK` rejects blank names.
- **Foreign keys:** every link column references its parent table.
  - All four foreign keys are `ON DELETE CASCADE`.
  - The reason: EF Core switches SQLite's foreign-key checks on for its connections. Without `CASCADE`, the API's `DELETE /api/quotes/{id}` would fail for any quote that has a tag or a category. With `CASCADE`, deleting a quote also removes its links.
- **Foreign-key checks:** SQLite only checks foreign keys when `PRAGMA foreign_keys = ON` is set **on the connection**. Both `tags-and-categories.sql` and `verify.sql` set it first.
- **Indexes:**
  - `IX_QuoteTags_TagId` and `IX_QuoteCategories_CategoryId` support lookups from the tag or category side;
  - the composite primary keys already cover `QuoteId`.

### `tags-and-categories.sql` is safe to re-run

- Inside one transaction, it drops **only its own four tables** (link tables first) and then recreates them and their data. Every run therefore ends in the same state.
- It never writes to `Quotes` or to any API table.
- Any manual changes to the four tables are lost on a re-run.
- This was tested: a second run on the same copy produced identical `verify.sql` output, and the `Quotes` table was unchanged.

## Sample data and edge cases

**Tags (9):** wisdom, learning, success, courage, kindness, persistence, change, truth, humour.
**Categories (3):** classic, modern, inspirational.

| Author          | Quotes (Ids) | Tagged / untagged | Categories                                    |
| --------------- | ------------ | ----------------- | --------------------------------------------- |
| Albert Einstein | 1–6          | 6 / 0             | classic (1, 3), modern (5), inspirational (6) |
| Mark Twain      | 7–11         | 4 / 1 (11)        | classic (9), modern (9, 10)                   |
| Maya Angelou    | 12–15        | 3 / 1 (15)        | modern (13, 14), inspirational (12)           |
| Confucius       | 16–18        | 3 / 0             | classic (16, 17)                              |
| Marcus Aurelius | 19–20        | **0** / 2         | classic (19)                                  |
| Oscar Wilde     | 21–22        | **0** / 2         | inspirational (21, 22)                        |

The edge cases are deliberate:

| Edge case                                  | Data                                                        | Effect on the answers                     |
| ------------------------------------------ | ----------------------------------------------------------- | ----------------------------------------- |
| Author with no tagged quotes               | Marcus Aurelius, Oscar Wilde                                | The Q1 answer                             |
| Author with tagged **and** untagged quotes | Twain (11 untagged), Angelou (15 untagged)                  | **Not** in Q1: one tagged quote is enough |
| Author with no tags but with a category    | Marcus Aurelius (classic), Oscar Wilde (inspirational)      | Categories don't affect Q1                |
| In both classic and modern                 | Einstein (different quotes), Twain (quote 9 is in **both**) | The Q2 answer                             |
| In only one of the two                     | Confucius, Marcus Aurelius (classic); Angelou (modern)      | Not in Q2                                 |
| In neither                                 | Oscar Wilde (inspirational only)                            | Not in Q2                                 |
| Tags shared by classic and modern          | learning, kindness, persistence                             | Appear **once** in Q3                     |
| Tag used only outside classic and modern   | `change` (quote 12, inspirational)                          | Not in Q3                                 |
| Tag used only on a quote with no category  | `truth` (quote 8)                                           | Not in Q3                                 |
| Unused tag                                 | `humour`                                                    | Not in Q3                                 |

## Solution (`set-operations.sql`)

**How the set operators work.** `EXCEPT`, `INTERSECT` and `UNION` combine the results of two `SELECT` statements:

- the two `SELECT`s must return the same number of columns, with compatible types;
- rows are compared on **all** their columns;
- the result contains **distinct** rows only;
- one `ORDER BY` at the end sorts the combined result.

### Q1: authors with quotes but no tags (`EXCEPT`)

```sql
SELECT q."Author"
FROM "Quotes" AS q
EXCEPT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
ORDER BY "Author";
```

**Result:** Marcus Aurelius, Oscar Wilde.

**Why `EXCEPT`:** the question is "all authors **minus** the authors with a tag".

- The first `SELECT` lists every author with a quote.
- The second lists every author with at least one tagged quote.
- `EXCEPT` returns the rows of the first that are not in the second.
- Twain and Angelou each have one untagged quote, but they also have tagged quotes, so they are removed. This is exactly "no tagged quote", not "has an untagged quote".

### Q2: authors in both classic and modern (`INTERSECT`)

```sql
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
INTERSECT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Author";
```

**Result:** Albert Einstein, Mark Twain.

**Why `INTERSECT`:**

- **"In both" means belonging to two sets at once.** The first `SELECT` is the set of authors with a classic quote, the second the set with a modern quote, and `INTERSECT` keeps the authors in both.
- **One `WHERE` can't do it:** `WHERE c.Name = 'classic' AND c.Name = 'modern'` would match nothing, because each joined row has only one category.
- **Einstein and Twain qualify in different ways:** Einstein through different quotes (1 and 3 are classic, 5 is modern), Twain through quote 9, which is in both categories.

### Q3: combined distinct tags across classic and modern (`UNION`)

```sql
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
UNION
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Tag";
```

**Result:** courage, kindness, learning, persistence, success, wisdom (6 tags).

**Why `UNION`:** the question asks for the **combined, distinct** list.

- `UNION` merges the classic tags (wisdom, learning, success, kindness, persistence: 5) and the modern tags (learning, kindness, courage, persistence: 4), and removes duplicates.
- The 3 shared tags appear once: 5 + 4 − 3 = **6**.
- `UNION ALL` would keep duplicates. Without removing them, the joins return **14** rows: one per tag link on a classic or modern quote.

## Actual results

From `evidences/01-results.txt` (SQLite 3.49.1, read-only, on the prepared copy):

| Query          | Result                                                    |
| -------------- | --------------------------------------------------------- |
| Q1 `EXCEPT`    | Marcus Aurelius, Oscar Wilde                              |
| Q2 `INTERSECT` | Albert Einstein, Mark Twain                               |
| Q3 `UNION`     | courage, kindness, learning, persistence, success, wisdom |

These are exactly the answers written in the header of `tags-and-categories.sql` before it was run.

## Verification

### `verify.sql`

`verify.sql` is read-only: it contains only `SELECT` statements and read-only `PRAGMA`s, and `PRAGMA foreign_keys = ON` changes only the connection.

- **Expected values:** worked out by hand from the data.
- **Two independent methods:** each answer is also recalculated **without the set operator**, and both results are compared with the expected list.
- The actual output is Part 1 of `evidences/02-verification.txt`.

| Section | Check                                                                                                   | Result                                                                              |
| ------- | ------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------- |
| 1       | Row counts                                                                                              | Quotes 22, Tags 9, QuoteTags 22, Categories 3, QuoteCategories 15 — 5 of 5 match ✅ |
| 2       | `Quotes` is still the Piece 1 seed data                                                                 | 22 rows, Ids 1–22, 6 authors, 22 NULL owners, sequence 22 ✅                        |
| 3a      | Integrity: enforcement, broken references (by PRAGMA **and** by `LEFT JOIN`), duplicate names and links | Foreign keys on; every count 0 ✅                                                   |
| 3b      | Declared foreign keys                                                                                   | 4, all `ON DELETE CASCADE` ✅                                                       |
| 4a      | Tagged / untagged quotes per author                                                                     | Einstein 6/0, Twain 4/1, Angelou 3/1, Confucius 3/0, Aurelius 0/2, Wilde 0/2 ✅     |
| 4b      | Q1: `EXCEPT` = `LEFT JOIN … HAVING COUNT(qt.QuoteId) = 0` = expected                                    | 6 of 6 authors match ✅                                                             |
| 5a      | Category membership per author                                                                          | As in the sample-data table ✅                                                      |
| 5b      | Q2: `INTERSECT` = `GROUP BY … HAVING COUNT(DISTINCT c.Name) = 2` = expected                             | 6 of 6 authors match ✅                                                             |
| 6a      | Q3, per tag: `UNION` = `SELECT DISTINCT … WHERE c.Name IN ('classic', 'modern')` = expected             | 9 of 9 tags match ✅                                                                |
| 6b      | Counting rule and `UNION ALL`                                                                           | 5 + 4 − 3 = 6 = `UNION` rows; `UNION ALL` 14 raw rows ✅                            |

In addition, a full dump of `Quotes` (`SELECT * … ORDER BY Id`) was identical before and after `tags-and-categories.sql`, and again after it was re-run.

### Constraint tests

Each test ran on its **own throwaway copy** of the prepared database, never on the live database. The full output is in Part 2 of `evidences/02-verification.txt`.

| Test                                              | Result                                                                                                  |
| ------------------------------------------------- | ------------------------------------------------------------------------------------------------------- |
| Tag link to quote 999, which doesn't exist        | Rejected: `FOREIGN KEY constraint failed`                                                               |
| Tag link to tag 99, which doesn't exist           | Rejected: `FOREIGN KEY constraint failed`                                                               |
| Category link to category 99, which doesn't exist | Rejected: `FOREIGN KEY constraint failed`                                                               |
| Duplicate link `(1, 1)` in `QuoteTags`            | Rejected: `UNIQUE constraint failed: QuoteTags.QuoteId, QuoteTags.TagId`                                |
| Tag named `'Wisdom'` (only the case differs)      | Rejected: `UNIQUE constraint failed: Tags.Name`                                                         |
| Blank tag name `'   '`                            | Rejected: `CHECK constraint failed: CK_Tags_Name`                                                       |
| Delete quote 9 (1 tag link, 2 category links)     | Allowed; `CASCADE` removed its 3 links. 21 quotes, 21 tag links, 13 category links, 0 broken references |

After each rejected insert, the counts were unchanged: 22 tag links, 9 tags, 15 category links.

## How to run

The SQLite command-line tool (`sqlite3`) is **not installed** on this machine. The scripts are run with the small .NET runner described in [Piece 2, How to run](../piece2/EXERCISE.md#how-to-run), step 1: a console project with `Microsoft.Data.Sqlite` 10.0.0 and a 29-line `Program.cs`. Without `--readonly` it opens the database for writing; with `--readonly` it opens it with `Mode=ReadOnly`.

The steps below were tested in this environment (Windows, PowerShell, .NET SDK 10), with a different temporary folder. They produced output identical to the evidence files, apart from a `NU1903` package warning that `dotnet run` prints first.

**1. Copy the database (from the repository root).**

Work on a copy: the live database stays unchanged, and it uses WAL mode, where opening it creates `-wal` and `-shm` files.

```powershell
$runner = "$env:TEMP\sqlrunner"
$copy   = "$env:TEMP\day7-piece3\quotes.db"
New-Item -ItemType Directory -Force (Split-Path $copy) | Out-Null
Copy-Item Day7\QuotesApi\quotes.db $copy -Force
(Get-FileHash Day7\QuotesApi\quotes.db).Hash
(Get-FileHash $copy).Hash
```

The two hashes must be equal; both were `9C8FD9D0…F87267`.

**2. Create the four tables on the copy.** This step writes, so there is no `--readonly`:

```powershell
dotnet run --project $runner -- $copy Day7\piece3\tags-and-categories.sql
```

**3. Run the solution and the checks, read-only.**

```powershell
dotnet run --project $runner -- --readonly $copy Day7\piece3\set-operations.sql
dotnet run --project $runner -- --readonly $copy Day7\piece3\verify.sql
```

Compare the output with `evidences/01-results.txt` and Part 1 of `evidences/02-verification.txt`.

**4. Optional: the constraint tests.**

- Copy the prepared database again, to a throwaway file.
- Run each test statement from Part 2 of `evidences/02-verification.txt` as its own `.sql` file, without `--readonly`.
- The runner stops at the first error, so a rejected insert ends with a `SqliteException` that shows the constraint message.

**Running on the live database.** Running `tags-and-categories.sql` on `Day7/QuotesApi/quotes.db` would add the four tables to the live API database. That has **not** been done.

**VS Code.** The SQL Server extension (`ms-mssql.mssql`) may underline SQLite-only syntax. These are dialect warnings: the scripts run without errors in SQLite.

## Notes

- **Names in filters:** the queries filter categories by name (`'classic'`, `'modern'`), which relies on the unique, case-insensitive `Categories.Name`.
- **Author names** are compared as text, as in Pieces 1 and 2.
- **Same table, two sides:** `EXCEPT` and `INTERSECT` compare the `Author` value only. Two different people with the same name would count as one author.
- **SQL Server:** the queries are standard SQL and run unchanged. The table script would need changes: no `PRAGMA` (SQL Server always enforces foreign keys), a case-insensitive collation instead of `COLLATE NOCASE`, and `DROP TABLE IF EXISTS` (SQL Server 2016 or newer).
