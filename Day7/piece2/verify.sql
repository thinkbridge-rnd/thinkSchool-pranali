-- Day 7, Piece 2: independent checks of running-count-gaps.sql.
-- Read-only: every statement is a SELECT. Each check rebuilds the solution
-- as a CTE named Result (same window, frame and ordering as the solution).

-- 1. Every quote appears exactly once. Expected: 31 and 31.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT
    (SELECT COUNT(*) FROM Result)                 AS "ResultRows",
    (SELECT COUNT(DISTINCT "Id") FROM Result)     AS "DistinctIds",
    (SELECT COUNT(*) FROM "Quotes")               AS "TableRows";

-- 2. Running count equals ROW_NUMBER() over the same order. Expected: 0 mismatches.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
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

-- 3. Each author's final running count equals their GROUP BY total
--    (the same counts as Task 1). Expected: 12 authors, 0 and 0.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
FinalCounts AS (
    SELECT "Author", MAX("RunningCount") AS "QuoteCount" FROM Result GROUP BY "Author"
),
Totals AS (
    SELECT "Author", COUNT(*) AS "QuoteCount" FROM "Quotes" GROUP BY "Author"
)
SELECT
    (SELECT COUNT(*) FROM FinalCounts) AS "AuthorsChecked",
    (SELECT COUNT(*) FROM (SELECT * FROM FinalCounts EXCEPT SELECT * FROM Totals) AS sub) AS "OnlyInRunningCount",
    (SELECT COUNT(*) FROM (SELECT * FROM Totals EXCEPT SELECT * FROM FinalCounts) AS sub) AS "OnlyInTotals";

-- 4. NULL gaps appear only on each author's first quote.
--    Expected: 12 NULL gaps (one per author), 0, 0.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT
    SUM("GapDays" IS NULL)                              AS "NullGaps",
    SUM("GapDays" IS NULL AND "RunningCount" <> 1)      AS "NullGapNotFirst",
    SUM("GapDays" IS NOT NULL AND "RunningCount" = 1)   AS "FirstQuoteWithGap"
FROM Result;

-- 5. Gaps recalculated WITHOUT LAG(): number each author's quotes, then
--    self-join every quote to the one numbered just before it.
--    Expected: 31 rows compared, 0 mismatches (NULL = NULL counts as a match).
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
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
           ROUND(julianday(cur."CreatedAt") - julianday(prev."CreatedAt"), 2) AS "GapDays"
    FROM Numbered AS cur
    LEFT JOIN Numbered AS prev
      ON prev."Author" = cur."Author" AND prev."RowNum" = cur."RowNum" - 1
)
SELECT COUNT(*) AS "RowsCompared",
       SUM(r."GapDays" IS NOT s."GapDays") AS "Mismatches"
FROM Result AS r
JOIN SelfJoinGaps AS s ON s."Id" = r."Id";

-- 6. Each author's gaps add up to (last CreatedAt - first CreatedAt).
--    The gaps are rounded, so a tiny difference is allowed (0.01 per gap).
--    Expected: 12 authors, 0 outside tolerance.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
),
PerAuthor AS (
    SELECT "Author",
           COUNT(*)                                                AS "Quotes",
           COALESCE(SUM("GapDays"), 0)                             AS "SumOfGaps",
           julianday(MAX("CreatedAt")) - julianday(MIN("CreatedAt")) AS "SpanDays"
    FROM Result
    GROUP BY "Author"
)
SELECT COUNT(*) AS "AuthorsChecked",
       SUM(ABS("SumOfGaps" - "SpanDays") > 0.01 * "Quotes") AS "OutsideTolerance",
       ROUND(MAX(ABS("SumOfGaps" - "SpanDays")), 4)          AS "LargestDifference"
FROM PerAuthor;

-- 7. Edge cases.
--    Einstein 30 -> 31: same timestamp, gap 0.0, counts 4 and 5.
--    Twain 22 -> 23: same day, fractional gap 0.31.
--    Lao Tzu (13) and Franklin (18): only quote, count 1, NULL gap.
WITH Result AS (
    SELECT "Author", "Id", "CreatedAt",
           COUNT(*) OVER (byAuthor ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount",
           LAG("CreatedAt") OVER byAuthor AS "PreviousCreatedAt",
           ROUND(julianday("CreatedAt") - julianday(LAG("CreatedAt") OVER byAuthor), 2) AS "GapDays"
    FROM "Quotes"
    WINDOW byAuthor AS (PARTITION BY "Author" ORDER BY "CreatedAt", "Id")
)
SELECT "Author", "Id", "CreatedAt", "PreviousCreatedAt", "RunningCount", "GapDays"
FROM Result
WHERE "Id" IN (13, 18, 22, 23, 30, 31)
ORDER BY "Author", "CreatedAt", "Id";

-- 8. The frame pitfall, shown on purpose for Einstein.
--    DefaultFrameCount: ORDER BY CreatedAt only, default frame (RANGE ... CURRENT ROW).
--    Rows with the same CreatedAt are "peers", so Ids 30 and 31 BOTH get 5.
--    RunningCount: the solution (CreatedAt, Id + ROWS frame) gives 4 and 5.
SELECT "Id", "CreatedAt",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt") AS "DefaultFrameCount",
       COUNT(*) OVER (PARTITION BY "Author" ORDER BY "CreatedAt", "Id"
                      ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS "RunningCount"
FROM "Quotes"
WHERE "Author" = 'Albert Einstein'
ORDER BY "CreatedAt", "Id";
