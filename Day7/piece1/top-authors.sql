-- Day 7, Piece 1: each author with their quote count and most recent quote.
-- Database: Day7/QuotesApi/quotes.db (the real Quotes API database, seeded by seed.sql).
-- "Most recent" = latest CreatedAt; Id DESC breaks ties between equal timestamps.
-- Two CTEs, one JOIN, no correlated subquery.
-- CreatedAt is UTC text written by EF Core ('yyyy-MM-dd HH:mm:ss[.fraction]+00:00'),
-- so comparing the text sorts it in time order (checked in verify.sql, section 2).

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
