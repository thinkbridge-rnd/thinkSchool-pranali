-- Day 7, Piece 2: per author, each quote with
--   1. a running count of that author's quotes;
--   2. the gap in days since their previous quote, using LAG().
-- Reads the Piece 1 database (Day7/piece1/quotes-day7.db) in read-only mode.
-- CreatedAt is practice sample data, not a real Quotes API timestamp.
--
-- byAuthor orders each author's quotes by CreatedAt, then Id, so equal
-- timestamps (Einstein, Ids 30 and 31) still have a fixed order.
-- GapDays = elapsed days, rounded to 2 decimals; NULL for an author's first quote.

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
