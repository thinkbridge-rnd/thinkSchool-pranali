-- Day 7, Piece 1: independent checks of top-authors.sql.
-- Database: Day7/QuotesApi/quotes.db (the real Quotes API database, seeded by seed.sql).
-- Read-only: every statement is a SELECT or a read-only PRAGMA.
-- The expected values come from the comments in seed.sql, not from running top-authors.sql.

-- 1. Target database: the AddQuoteCreatedAt migration is applied and CreatedAt is NOT NULL.
--    Expected: 7 migrations, latest 20261214103016_AddQuoteCreatedAt; CreatedAt TEXT, notnull 1.
SELECT COUNT(*) AS "Migrations", MAX("MigrationId") AS "LatestMigration" FROM "__EFMigrationsHistory";
SELECT "name", "type", "notnull", "dflt_value" FROM pragma_table_info('Quotes') WHERE "name" = 'CreatedAt';

-- 2. Data quality. Expected: 22 quotes, 6 authors, 22 NULL owners, 0 in every other column.
--    Unparseable:     CreatedAt that julianday() cannot read.
--    NonUtc:          CreatedAt not ending in +00:00.
--    OrderInversions: pairs of rows where comparing the text gives a different order than
--                     comparing the actual times (julianday). 0 means ORDER BY "CreatedAt" is safe.
SELECT COUNT(*) AS "TotalQuotes", COUNT(DISTINCT "Author") AS "Authors",
       SUM("CreatedByUserId" IS NULL) AS "NullOwners",
       SUM(julianday("CreatedAt") IS NULL) AS "Unparseable",
       SUM("CreatedAt" NOT LIKE '%+00:00') AS "NonUtc"
FROM "Quotes";
SELECT COUNT(*) AS "OrderInversions"
FROM "Quotes" AS a
JOIN "Quotes" AS b
  ON (a."CreatedAt" < b."CreatedAt") <> (julianday(a."CreatedAt") < julianday(b."CreatedAt"));

-- 3. Quote counts per author, compared with the counts in seed.sql.
--    Expected: 6 rows, Match = 1 on every row.
WITH Expected("Author", "ExpectedCount") AS (
    VALUES ('Albert Einstein', 6), ('Mark Twain', 5), ('Maya Angelou', 4),
           ('Confucius', 3), ('Marcus Aurelius', 2), ('Oscar Wilde', 2)
),
Actual AS (
    SELECT "Author", COUNT(*) AS "ActualCount", GROUP_CONCAT("Id", ',') AS "Ids"
    FROM (SELECT "Author", "Id" FROM "Quotes" ORDER BY "Author", "Id") AS sub
    GROUP BY "Author"
)
SELECT e."Author", e."ExpectedCount", a."ActualCount", a."Ids",
       e."ExpectedCount" = a."ActualCount" AS "Match"
FROM Expected AS e
LEFT JOIN Actual AS a ON a."Author" = e."Author"
ORDER BY e."ExpectedCount" DESC, e."Author";

-- 4. Latest quote per author WITHOUT a window function: latest CreatedAt per author
--    (GROUP BY + MAX), then the highest Id among the rows at that time, compared with seed.sql.
--    Expected: 6 rows, Match = 1 on every row (Ids 6, 8, 14, 17, 20, 21).
WITH Expected("Author", "ExpectedId") AS (
    VALUES ('Albert Einstein', 6), ('Mark Twain', 8), ('Maya Angelou', 14),
           ('Confucius', 17), ('Marcus Aurelius', 20), ('Oscar Wilde', 21)
),
LatestTime AS (
    SELECT "Author", MAX("CreatedAt") AS "MaxCreatedAt"
    FROM "Quotes"
    GROUP BY "Author"
),
LatestId AS (
    SELECT lt."Author", lt."MaxCreatedAt", MAX(q."Id") AS "MaxId"
    FROM LatestTime AS lt
    JOIN "Quotes" AS q ON q."Author" = lt."Author" AND q."CreatedAt" = lt."MaxCreatedAt"
    GROUP BY lt."Author", lt."MaxCreatedAt"
)
SELECT e."Author", e."ExpectedId", l."MaxId" AS "ActualId", l."MaxCreatedAt",
       e."ExpectedId" = l."MaxId" AS "Match"
FROM Expected AS e
LEFT JOIN LatestId AS l ON l."Author" = e."Author"
ORDER BY e."Author";

-- 5. Tie-breaking and ordering traps built into the seed data.
-- 5a. Rows of one author that share the same CreatedAt.
--     Expected: one row - Albert Einstein, 2026-11-28 18:45:00+00:00, Ids 5,6.
SELECT "Author", "CreatedAt", COUNT(*) AS "RowsWithSameTime", GROUP_CONCAT("Id", ',') AS "Ids"
FROM (SELECT "Author", "CreatedAt", "Id" FROM "Quotes" ORDER BY "Id") AS sub
GROUP BY "Author", "CreatedAt"
HAVING COUNT(*) > 1;

-- 5b. Einstein's top 3 by the solution's ordering (CreatedAt DESC, Id DESC).
--     Expected: Id 6 ranked 1, Id 5 ranked 2 (same time), Id 4 ranked 3.
SELECT "Id", "CreatedAt", "Text",
       ROW_NUMBER() OVER (ORDER BY "CreatedAt" DESC, "Id" DESC) AS "Rank"
FROM "Quotes"
WHERE "Author" = 'Albert Einstein'
ORDER BY "Rank"
LIMIT 3;

-- 5c. Latest by time versus highest Id, per author. Where they differ, a query that ordered
--     by Id instead of CreatedAt would pick the wrong quote.
--     Expected: LatestByTime 6, 17, 20, 8, 14, 21 and HighestId 6, 18, 20, 11, 15, 22;
--     SameRow = 0 for Confucius (17 vs 18, half a second apart), Mark Twain (8 vs 11),
--     Maya Angelou (14 vs 15, one second apart) and Oscar Wilde (21 vs 22).
WITH ByTime AS (
    SELECT "Author", "Id",
           ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt" DESC, "Id" DESC) AS "RowNum"
    FROM "Quotes"
),
ById AS (
    SELECT "Author", MAX("Id") AS "HighestId" FROM "Quotes" GROUP BY "Author"
)
SELECT t."Author", t."Id" AS "LatestByTime", i."HighestId", t."Id" = i."HighestId" AS "SameRow"
FROM ByTime AS t
JOIN ById AS i ON i."Author" = t."Author"
WHERE t."RowNum" = 1
ORDER BY t."Author";

-- 5d. Confucius Ids 17 and 18: '08:30:00.5' must be later than '08:30:00', both as text and as time.
--     Expected: TextLater 1, TimeLater 1, DiffSeconds 0.5.
SELECT a."CreatedAt" AS "Id17", b."CreatedAt" AS "Id18",
       a."CreatedAt" > b."CreatedAt" AS "TextLater",
       julianday(a."CreatedAt") > julianday(b."CreatedAt") AS "TimeLater",
       ROUND((julianday(a."CreatedAt") - julianday(b."CreatedAt")) * 86400, 3) AS "DiffSeconds"
FROM "Quotes" AS a, "Quotes" AS b
WHERE a."Id" = 17 AND b."Id" = 18;

-- 6. The final query output.
--    Final is a copy of the statement in top-authors.sql (keep the two identical).
--    Expected is the answer worked out from seed.sql: 6 authors (fewer than the 10 allowed),
--    in this exact order, with these exact values.
-- 6a. Row by row, including position. Expected: 6 rows, Match = 1 on every row.
WITH Final AS (
    SELECT ROW_NUMBER() OVER (
               ORDER BY "QuoteCount" DESC, "Author" ASC
           ) AS "Position", *
    FROM (
        WITH RankedQuotes AS (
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
        LIMIT 10
    )
),
Expected("Position", "Author", "QuoteCount", "LatestQuoteId", "LatestCreatedAt") AS (
    VALUES (1, 'Albert Einstein', 6, 6,  '2026-11-28 18:45:00+00:00'),
           (2, 'Mark Twain',      5, 8,  '2026-12-05 16:20:00+00:00'),
           (3, 'Maya Angelou',    4, 14, '2026-12-01 00:00:00+00:00'),
           (4, 'Confucius',       3, 17, '2026-11-20 08:30:00.5+00:00'),
           (5, 'Marcus Aurelius', 2, 20, '2026-11-25 12:00:00+00:00'),
           (6, 'Oscar Wilde',     2, 21, '2026-11-25 12:00:00+00:00')
)
SELECT e."Position", e."Author", f."Author" AS "ActualAuthor",
       f."QuoteCount", f."LatestQuoteId", f."LatestCreatedAt",
       (f."Author" = e."Author" AND f."QuoteCount" = e."QuoteCount"
        AND f."LatestQuoteId" = e."LatestQuoteId" AND f."LatestCreatedAt" = e."LatestCreatedAt") AS "Match"
FROM Expected AS e
LEFT JOIN Final AS f ON f."Position" = e."Position"
ORDER BY e."Position";

-- 6b. Each latest quote's text is the text stored under that Id, and the final query returns
--     exactly one row per author. Expected: FinalRows 6, DistinctAuthors 6, TextMismatches 0.
WITH RankedQuotes AS (
    SELECT "Id", "Author", "Text",
           ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt" DESC, "Id" DESC) AS "RowNum"
    FROM "Quotes"
),
AuthorCounts AS (
    SELECT "Author", COUNT(*) AS "QuoteCount" FROM "Quotes" GROUP BY "Author"
),
Final AS (
    SELECT ac."Author", rq."Id" AS "LatestQuoteId", rq."Text" AS "LatestQuote"
    FROM AuthorCounts AS ac
    JOIN RankedQuotes AS rq ON rq."Author" = ac."Author" AND rq."RowNum" = 1
)
SELECT COUNT(*) AS "FinalRows",
       COUNT(DISTINCT f."Author") AS "DistinctAuthors",
       SUM(f."LatestQuote" <> q."Text") AS "TextMismatches"
FROM Final AS f
JOIN "Quotes" AS q ON q."Id" = f."LatestQuoteId";
