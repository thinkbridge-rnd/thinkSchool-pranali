-- Day 7, Piece 2: per author, each quote with
--   1. a running count of that author's quotes;
--   2. the gap since their previous quote, using LAG().
-- Database: Day7/QuotesApi/quotes.db (the real Quotes API database; the 22 quotes
-- inserted by Day7/piece1/seed.sql). Read-only: one SELECT.
-- CreatedAt is UTC text written by EF Core ('yyyy-MM-dd HH:mm:ss[.fraction]+00:00');
-- julianday() reads it, including the +00:00 offset and fractional seconds.
--
-- byAuthor orders each author's quotes by CreatedAt, then Id, so equal timestamps
-- (Einstein, Ids 5 and 6) still have a fixed order.
-- GapDays    = elapsed days, rounded to 2 decimals.
-- GapSeconds = elapsed seconds, rounded to 1 decimal. It shows gaps that round to 0 days:
--              Einstein 5 -> 6 is 0 s (same timestamp), Confucius 18 -> 17 is 0.5 s,
--              Angelou 15 -> 14 is 1 s.
-- Both gaps are NULL for an author's first quote (LAG() has no previous row).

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
