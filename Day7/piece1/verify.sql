-- Day 7, Piece 1: independent checks of top-authors.sql.

-- 1. Totals: expected 31 quotes and 12 authors.
SELECT COUNT(*) AS "TotalQuotes", COUNT(DISTINCT "Author") AS "Authors" FROM "Quotes";

-- 2. Every author's quotes in Id order, to check counts and latest quote by eye.
SELECT "Author", COUNT(*) AS "QuoteCount", MAX("Id") AS "MaxId", GROUP_CONCAT("Id", ',') AS "AllIds"
FROM (SELECT "Author", "Id" FROM "Quotes" ORDER BY "Author", "Id") AS sub
GROUP BY "Author"
ORDER BY "QuoteCount" DESC, "Author";

-- 3. Same answer by a different method (GROUP BY + MAX(Id), joined back).
--    Rows in the CTE result that this method does not produce, and the reverse.
--    Expected: 0 mismatches.
WITH Cte AS (
    SELECT ac."Author", ac."QuoteCount", rq."Id" AS "LatestQuoteId", rq."Text" AS "LatestQuote"
    FROM (SELECT "Author", COUNT(*) AS "QuoteCount" FROM "Quotes" GROUP BY "Author") AS ac
    JOIN (SELECT "Id", "Author", "Text",
                 ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "Id" DESC) AS "RowNum"
          FROM "Quotes") AS rq
      ON rq."Author" = ac."Author" AND rq."RowNum" = 1
),
Alt AS (
    SELECT m."Author", m."QuoteCount", q."Id" AS "LatestQuoteId", q."Text" AS "LatestQuote"
    FROM (SELECT "Author", COUNT(*) AS "QuoteCount", MAX("Id") AS "MaxId" FROM "Quotes" GROUP BY "Author") AS m
    JOIN "Quotes" AS q ON q."Id" = m."MaxId"
)
SELECT
    (SELECT COUNT(*) FROM (SELECT * FROM Cte EXCEPT SELECT * FROM Alt) AS sub) AS "OnlyInCte",
    (SELECT COUNT(*) FROM (SELECT * FROM Alt EXCEPT SELECT * FROM Cte) AS sub) AS "OnlyInAlt";
