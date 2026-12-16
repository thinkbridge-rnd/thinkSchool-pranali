-- Day 7, Piece 2: independent checks of running-count-gaps.sql.
-- Database: Day7/QuotesApi/quotes.db (the 22 quotes from Day7/piece1/seed.sql).
-- Read-only: every statement is a SELECT.
-- Each check rebuilds the solution as a CTE named Result (same window, frame, ordering
-- and gap formulas as running-count-gaps.sql; keep them identical).
-- Expected values were worked out by hand from the timestamps in seed.sql.

-- 1. Every quote appears exactly once. Expected: 22, 22, 22.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT (SELECT COUNT(*) FROM Result)             AS "ResultRows",
       (SELECT COUNT(DISTINCT "Id") FROM Result) AS "DistinctIds",
       (SELECT COUNT(*) FROM "Quotes")           AS "TableRows";

-- 2. Every row against the hand-worked expected values.
--    ExpectedPrevId is the author's previous quote in TIME order (NULL = first quote).
--    Expected: 22 rows, Match = 1 on every row.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           LAG("CreatedAt") OVER byAuthor AS "PreviousCreatedAt",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays",
           ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
Expected("Id", "ExpectedRunningCount", "ExpectedPrevId", "ExpectedGapSeconds", "ExpectedGapDays") AS (
    VALUES
        -- Albert Einstein: 5 and 6 share a timestamp (0 s)
        (1, 1, NULL, NULL, NULL), (2, 2, 1, 1143000, 13.23), (3, 3, 2, 1619100, 18.74),
        (4, 4, 3, 611100, 7.07),  (5, 5, 4, 1586700, 18.36), (6, 6, 5, 0, 0),
        -- Confucius: 18 (08:30:00) comes before 17 (08:30:00.5), 0.5 s apart
        (16, 1, NULL, NULL, NULL), (18, 2, 16, 3375900, 39.07), (17, 3, 18, 0.5, 0),
        -- Marcus Aurelius
        (19, 1, NULL, NULL, NULL), (20, 2, 19, 2660400, 30.79),
        -- Mark Twain: time order is 11, 7, 9, 10, 8 (not Id order)
        (11, 1, NULL, NULL, NULL), (7, 2, 11, 351000, 4.06), (9, 3, 7, 1308600, 15.15),
        (10, 4, 9, 2016300, 23.34), (8, 5, 10, 1977300, 22.89),
        -- Maya Angelou: 15 (23:59:59) comes before 14 (00:00:00 next day), 1 s apart
        (12, 1, NULL, NULL, NULL), (13, 2, 12, 3527100, 40.82), (15, 3, 13, 1088999, 12.6),
        (14, 4, 15, 1, 0),
        -- Oscar Wilde: 22 comes before 21
        (22, 1, NULL, NULL, NULL), (21, 2, 22, 2217000, 25.66)
)
SELECT r."Author", r."Id", r."RunningCount", e."ExpectedPrevId",
       r."PreviousCreatedAt", r."GapSeconds", r."GapDays",
       (r."RunningCount" = e."ExpectedRunningCount"
        AND r."PreviousCreatedAt" IS p."CreatedAt"
        AND r."GapSeconds" IS e."ExpectedGapSeconds"
        AND r."GapDays" IS e."ExpectedGapDays") AS "Match"
FROM Expected AS e
LEFT JOIN Result AS r ON r."Id" = e."Id"
LEFT JOIN "Quotes" AS p ON p."Id" = e."ExpectedPrevId"
ORDER BY r."Author", r."RunningCount";

-- 3. Running count equals ROW_NUMBER() over the same order. Expected: 22 compared, 0 mismatches.
WITH Result AS (
    SELECT "Id",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
Numbered AS (
    SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id") AS "RowNum"
    FROM "Quotes"
)
SELECT COUNT(*) AS "RowsCompared",
       SUM(r."RunningCount" <> n."RowNum") AS "Mismatches"
FROM Result AS r
JOIN Numbered AS n ON n."Id" = r."Id";

-- 4. Each author's final running count equals their GROUP BY total (Piece 1's counts).
--    Expected: 6 authors, 0 mismatches (6, 5, 4, 3, 2, 2).
WITH Result AS (
    SELECT "Author",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
FinalCounts AS (
    SELECT "Author", MAX("RunningCount") AS "FinalRunningCount" FROM Result GROUP BY "Author"
),
Totals AS (
    SELECT "Author", COUNT(*) AS "QuoteCount" FROM "Quotes" GROUP BY "Author"
)
SELECT COUNT(*) AS "AuthorsChecked",
       SUM(f."FinalRunningCount" <> t."QuoteCount") AS "Mismatches",
       GROUP_CONCAT(t."Author" || '=' || f."FinalRunningCount", ', ') AS "FinalCounts"
FROM Totals AS t
JOIN FinalCounts AS f ON f."Author" = t."Author";

-- 5. NULL gaps appear only on each author's first quote.
--    Expected: 6 NULL gaps (one per author), 0, 0.
WITH Result AS (
    SELECT COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT SUM("GapSeconds" IS NULL)                            AS "NullGaps",
       SUM("GapSeconds" IS NULL AND "RunningCount" <> 1)    AS "NullGapNotFirst",
       SUM("GapSeconds" IS NOT NULL AND "RunningCount" = 1) AS "FirstQuoteWithGap"
FROM Result;

-- 6. Gaps recalculated WITHOUT LAG(): number each author's quotes in time order, then
--    self-join every quote to the one numbered just before it.
--    Expected: 22 compared, 0 and 0 (NULL = NULL counts as a match).
WITH Result AS (
    SELECT "Id",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays",
           ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
Numbered AS (
    SELECT "Id", "Author", "CreatedAt",
           ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id") AS "RowNum"
    FROM "Quotes"
),
SelfJoinGaps AS (
    SELECT cur."Id",
           ROUND(julianday(cur."CreatedAt") - julianday(prev."CreatedAt"), 2) AS "GapDays",
           ROUND((julianday(cur."CreatedAt") - julianday(prev."CreatedAt")) * 86400, 1) AS "GapSeconds"
    FROM Numbered AS cur
    LEFT JOIN Numbered AS prev
      ON prev."Author" = cur."Author" AND prev."RowNum" = cur."RowNum" - 1
)
SELECT COUNT(*) AS "RowsCompared",
       SUM(r."GapDays" IS NOT s."GapDays")       AS "GapDaysMismatches",
       SUM(r."GapSeconds" IS NOT s."GapSeconds") AS "GapSecondsMismatches"
FROM Result AS r
JOIN SelfJoinGaps AS s ON s."Id" = r."Id";

-- 7. Each author's gaps add up to (last CreatedAt - first CreatedAt).
--    GapSeconds is rounded to 0.1 s, so a difference of up to 0.05 s per gap is allowed.
--    Expected: 6 authors, 0 outside tolerance.
WITH Result AS (
    SELECT "Author", "CreatedAt",
           ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
PerAuthor AS (
    SELECT "Author",
           COUNT(*)                                                           AS "Quotes",
           COALESCE(SUM("GapSeconds"), 0)                                     AS "SumOfGapSeconds",
           (julianday(MAX("CreatedAt")) - julianday(MIN("CreatedAt"))) * 86400 AS "SpanSeconds"
    FROM Result
    GROUP BY "Author"
)
SELECT COUNT(*) AS "AuthorsChecked",
       SUM(ABS("SumOfGapSeconds" - "SpanSeconds") > 0.05 * "Quotes") AS "OutsideTolerance",
       ROUND(MAX(ABS("SumOfGapSeconds" - "SpanSeconds")), 4)          AS "LargestDifferenceSeconds"
FROM PerAuthor;

-- 8. The three gaps that round to 0 days. GapDays cannot tell them apart; GapSeconds can.
--    Expected: Einstein 5 -> 6: 0 s; Confucius 18 -> 17: 0.5 s; Angelou 15 -> 14: 1 s.
--    GapDays is 0 on all three.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           LAG("Id") OVER byAuthor        AS "PreviousId",
           LAG("CreatedAt") OVER byAuthor AS "PreviousCreatedAt",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays",
           ROUND((julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor)) * 86400, 1) AS "GapSeconds"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT "Author", "PreviousId", "Id", "PreviousCreatedAt", "CreatedAt", "GapDays", "GapSeconds"
FROM Result
WHERE "Id" IN (6, 17, 14)
ORDER BY "GapSeconds";

-- 9. Mark Twain: LAG() follows time order, not Id order.
--    PrevIdByTime: the solution's order (CreatedAt, Id).
--    PrevIdById:   what LAG() would return if the window were ordered by Id.
--    Expected time order 11, 7, 9, 10, 8 with PrevIdByTime NULL, 11, 7, 9, 10;
--    Id 11 (highest Id) is FIRST in time, so it has no previous quote.
SELECT "Id", "CreatedAt",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id"
                      ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)   AS "RunningCount",
       LAG("Id") OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id") AS "PrevIdByTime",
       LAG("Id") OVER (PARTITION BY "Author" ORDER BY "Id")              AS "PrevIdById"
FROM "Quotes"
WHERE "Author" = 'Mark Twain'
ORDER BY "CreatedAt", "Id";

-- 10. ROWS versus RANGE, shown on Einstein's equal timestamps (Ids 5 and 6).
--     RowsSolution:       the solution - ORDER BY CreatedAt, Id with ROWS          -> 5, 6
--     DefaultFrame:       ORDER BY CreatedAt only, no frame = RANGE ... CURRENT ROW -> 6, 6
--                         (rows with the same CreatedAt are peers and are counted together)
--     RangeWithIdInOrder: RANGE frame, but ORDER BY CreatedAt, Id (no peers left)    -> 5, 6
--     Expected: rows 1-4 equal in all three columns; Ids 5 and 6 as above.
SELECT "Id", "CreatedAt",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id"
                      ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)  AS "RowsSolution",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt")       AS "DefaultFrame",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id"
                      RANGE BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RangeWithIdInOrder"
FROM "Quotes"
WHERE "Author" = 'Albert Einstein'
ORDER BY "CreatedAt", "Id";
