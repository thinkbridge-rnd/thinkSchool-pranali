-- Day 7, Piece 1: independent checks of top-authors.sql.

-- 1. Totals: expected 31 quotes and 12 authors.
SELECT COUNT(*) AS "TotalQuotes", COUNT(DISTINCT "Author") AS "Authors" FROM "Quotes";

-- 2. Timestamp quality. Expected: 0 in both columns.
--    InvalidCreatedAt: missing or not a valid date.
--    OutOfOrder:       a row with an EARLIER CreatedAt than the row with the previous Id.
SELECT
    (SELECT COUNT(*) FROM "Quotes" WHERE julianday("CreatedAt") IS NULL) AS "InvalidCreatedAt",
    (SELECT COUNT(*) FROM (
        SELECT "CreatedAt", LAG("CreatedAt") OVER (ORDER BY "Id") AS "PrevCreatedAt"
        FROM "Quotes") AS sub
     WHERE "CreatedAt" < "PrevCreatedAt") AS "OutOfOrder";

-- 3. Every author's quotes: count, first and last timestamp, and all Ids.
SELECT "Author", COUNT(*) AS "QuoteCount", MIN("CreatedAt") AS "FirstCreatedAt",
       MAX("CreatedAt") AS "LastCreatedAt", GROUP_CONCAT("Id", ',') AS "AllIds"
FROM (SELECT "Author", "Id", "CreatedAt" FROM "Quotes" ORDER BY "Author", "Id") AS sub
GROUP BY "Author"
ORDER BY "QuoteCount" DESC, "Author";

-- 4. Timestamp ties within one author: rows that share the same CreatedAt.
--    Expected: Albert Einstein, Ids 30 and 31, both at 2026-11-10 10:00:00.
SELECT "Author", "CreatedAt", COUNT(*) AS "RowsWithSameTime", GROUP_CONCAT("Id", ',') AS "Ids"
FROM "Quotes"
GROUP BY "Author", "CreatedAt"
HAVING COUNT(*) > 1;

-- 5. Tie-breaker: the row ranked first (as in top-authors.sql) for each tied author.
--    Expected: Id 31 (the higher Id), "The important thing is not to stop questioning."
WITH Ranked AS (
    SELECT "Author", "Id", "CreatedAt", "Text",
           ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt" DESC, "Id" DESC) AS "RowNum"
    FROM "Quotes"
),
TiedAuthors AS (
    SELECT DISTINCT "Author"
    FROM "Quotes"
    GROUP BY "Author", "CreatedAt"
    HAVING COUNT(*) > 1
)
SELECT r."Author", r."Id" AS "SelectedId", r."CreatedAt", r."Text" AS "SelectedQuote"
FROM Ranked AS r
JOIN TiedAuthors AS t ON t."Author" = r."Author"
WHERE r."RowNum" = 1;

-- 6. Same answer by different methods, compared in both directions with EXCEPT.
--    Cte:    the top-authors.sql logic (ROW_NUMBER by CreatedAt DESC, Id DESC).
--    ByTime: GROUP BY only - latest CreatedAt per author, then the highest Id
--            among the rows at that time, joined back.
--    ById:   the original Task 1 rule - highest Id per author.
--    Expected: 0 in every column.
WITH Cte AS (
    SELECT ac."Author", ac."QuoteCount", rq."Id" AS "LatestQuoteId", rq."Text" AS "LatestQuote"
    FROM (SELECT "Author", COUNT(*) AS "QuoteCount" FROM "Quotes" GROUP BY "Author") AS ac
    JOIN (SELECT "Id", "Author", "Text",
                 ROW_NUMBER() OVER (PARTITION BY "Author" ORDER BY "CreatedAt" DESC, "Id" DESC) AS "RowNum"
          FROM "Quotes") AS rq
      ON rq."Author" = ac."Author" AND rq."RowNum" = 1
),
LatestTime AS (
    SELECT "Author", COUNT(*) AS "QuoteCount", MAX("CreatedAt") AS "MaxCreatedAt"
    FROM "Quotes"
    GROUP BY "Author"
),
LatestIdAtThatTime AS (
    SELECT lt."Author", lt."QuoteCount", MAX(q."Id") AS "MaxId"
    FROM LatestTime AS lt
    JOIN "Quotes" AS q ON q."Author" = lt."Author" AND q."CreatedAt" = lt."MaxCreatedAt"
    GROUP BY lt."Author", lt."QuoteCount"
),
ByTime AS (
    SELECT l."Author", l."QuoteCount", q."Id" AS "LatestQuoteId", q."Text" AS "LatestQuote"
    FROM LatestIdAtThatTime AS l
    JOIN "Quotes" AS q ON q."Id" = l."MaxId"
),
ById AS (
    SELECT m."Author", m."QuoteCount", q."Id" AS "LatestQuoteId", q."Text" AS "LatestQuote"
    FROM (SELECT "Author", COUNT(*) AS "QuoteCount", MAX("Id") AS "MaxId" FROM "Quotes" GROUP BY "Author") AS m
    JOIN "Quotes" AS q ON q."Id" = m."MaxId"
)
SELECT
    (SELECT COUNT(*) FROM (SELECT * FROM Cte EXCEPT SELECT * FROM ByTime) AS sub) AS "OnlyInCte_vs_ByTime",
    (SELECT COUNT(*) FROM (SELECT * FROM ByTime EXCEPT SELECT * FROM Cte) AS sub) AS "OnlyInByTime",
    (SELECT COUNT(*) FROM (SELECT * FROM Cte EXCEPT SELECT * FROM ById) AS sub) AS "OnlyInCte_vs_ById",
    (SELECT COUNT(*) FROM (SELECT * FROM ById EXCEPT SELECT * FROM Cte) AS sub) AS "OnlyInById";
