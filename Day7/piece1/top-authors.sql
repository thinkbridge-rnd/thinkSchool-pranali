-- Day 7, Piece 1: each author with their quote count and most recent quote.
-- "Most recent" = highest Id (the Quotes table has no created-at column).
-- Two CTEs, one JOIN, no correlated subquery.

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
