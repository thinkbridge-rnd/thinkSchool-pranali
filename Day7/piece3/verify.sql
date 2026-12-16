-- Day 7, Piece 3: independent checks of tags-and-categories.sql and set-operations.sql.
-- Database: Day7/QuotesApi/quotes.db, after tags-and-categories.sql has been run.
-- Read-only: SELECT statements and read-only PRAGMAs only. PRAGMA foreign_keys = ON
-- changes only this connection's setting, not the database.
-- Expected values were worked out by hand from the data in tags-and-categories.sql.
-- Each answer is checked against the expected list AND against a second method
-- that does not use the set operator.

PRAGMA foreign_keys = ON;

-- 1. Row counts. Expected: Quotes 22, Tags 9, QuoteTags 22, Categories 3, QuoteCategories 15.
WITH Expected("TableName", "ExpectedRows") AS (
    VALUES ('Quotes', 22), ('Tags', 9), ('QuoteTags', 22), ('Categories', 3), ('QuoteCategories', 15)
),
Actual("TableName", "ActualRows") AS (
    SELECT 'Quotes', COUNT(*) FROM "Quotes"
    UNION ALL SELECT 'Tags', COUNT(*) FROM "Tags"
    UNION ALL SELECT 'QuoteTags', COUNT(*) FROM "QuoteTags"
    UNION ALL SELECT 'Categories', COUNT(*) FROM "Categories"
    UNION ALL SELECT 'QuoteCategories', COUNT(*) FROM "QuoteCategories"
)
SELECT e."TableName", e."ExpectedRows", a."ActualRows", e."ExpectedRows" = a."ActualRows" AS "Match"
FROM Expected AS e
JOIN Actual AS a ON a."TableName" = e."TableName";

-- 2. The 22 quotes are still the Piece 1 seed data.
--    Expected: 22 rows, Ids 1-22, 6 authors, 22 NULL owners, sqlite_sequence for Quotes = 22.
SELECT COUNT(*) AS "Quotes", MIN("Id") AS "MinId", MAX("Id") AS "MaxId",
       COUNT(DISTINCT "Author") AS "Authors", SUM("CreatedByUserId" IS NULL) AS "NullOwners",
       (SELECT "seq" FROM "sqlite_sequence" WHERE "name" = 'Quotes') AS "QuotesSequence"
FROM "Quotes";

-- 3. Integrity.
-- 3a. Enforcement on, no broken references (PRAGMA and a LEFT JOIN check), no duplicates.
--     Expected: ForeignKeysOn 1, every other column 0.
SELECT
    (SELECT "foreign_keys" FROM pragma_foreign_keys)                                   AS "ForeignKeysOn",
    (SELECT COUNT(*) FROM pragma_foreign_key_check)                                    AS "BrokenForeignKeys",
    (SELECT COUNT(*) FROM "QuoteTags" AS qt LEFT JOIN "Quotes" AS q ON q."Id" = qt."QuoteId"
      WHERE q."Id" IS NULL)                                                            AS "TagLinksWithoutQuote",
    (SELECT COUNT(*) FROM "QuoteTags" AS qt LEFT JOIN "Tags" AS t ON t."Id" = qt."TagId"
      WHERE t."Id" IS NULL)                                                            AS "TagLinksWithoutTag",
    (SELECT COUNT(*) FROM "QuoteCategories" AS qc LEFT JOIN "Quotes" AS q ON q."Id" = qc."QuoteId"
      WHERE q."Id" IS NULL)                                                            AS "CategoryLinksWithoutQuote",
    (SELECT COUNT(*) FROM "QuoteCategories" AS qc LEFT JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
      WHERE c."Id" IS NULL)                                                            AS "CategoryLinksWithoutCategory",
    (SELECT COUNT(*) FROM (SELECT lower("Name") FROM "Tags" GROUP BY lower("Name") HAVING COUNT(*) > 1))
                                                                                       AS "DuplicateTagNames",
    (SELECT COUNT(*) FROM (SELECT lower("Name") FROM "Categories" GROUP BY lower("Name") HAVING COUNT(*) > 1))
                                                                                       AS "DuplicateCategoryNames",
    (SELECT COUNT(*) FROM (SELECT 1 FROM "QuoteTags" GROUP BY "QuoteId", "TagId" HAVING COUNT(*) > 1))
                                                                                       AS "DuplicateTagLinks",
    (SELECT COUNT(*) FROM (SELECT 1 FROM "QuoteCategories" GROUP BY "QuoteId", "CategoryId" HAVING COUNT(*) > 1))
                                                                                       AS "DuplicateCategoryLinks";

-- 3b. The declared foreign keys. Expected: 4 rows, all ON DELETE CASCADE.
SELECT 'QuoteTags' AS "TableName", "from" AS "FromColumn", "table" AS "ToTable", "to" AS "ToColumn", "on_delete" AS "OnDelete"
FROM pragma_foreign_key_list('QuoteTags')
UNION ALL
SELECT 'QuoteCategories', "from", "table", "to", "on_delete"
FROM pragma_foreign_key_list('QuoteCategories')
ORDER BY 1, 2;

-- 4. Q1 (EXCEPT): authors with quotes but no tags.
-- 4a. Tagged and untagged quotes per author (the edge cases).
--     Expected: Einstein 6/0, Twain 4/1, Angelou 3/1, Confucius 3/0,
--               Marcus Aurelius 0/2, Oscar Wilde 0/2.
SELECT q."Author",
       COUNT(*) AS "Quotes",
       SUM(EXISTS (SELECT 1 FROM "QuoteTags" AS qt WHERE qt."QuoteId" = q."Id"))     AS "Tagged",
       SUM(NOT EXISTS (SELECT 1 FROM "QuoteTags" AS qt WHERE qt."QuoteId" = q."Id")) AS "Untagged"
FROM "Quotes" AS q
GROUP BY q."Author"
ORDER BY q."Author";

-- 4b. Per author: in the EXCEPT answer? in the LEFT JOIN / GROUP BY answer? expected?
--     Expected: 6 rows, Match = 1 on every row; only Marcus Aurelius and Oscar Wilde have 1s.
WITH Expected("Author") AS (VALUES ('Marcus Aurelius'), ('Oscar Wilde')),
ByExcept AS (
    SELECT q."Author" FROM "Quotes" AS q
    EXCEPT
    SELECT q."Author" FROM "Quotes" AS q JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
),
ByLeftJoin AS (
    SELECT q."Author"
    FROM "Quotes" AS q
    LEFT JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
    GROUP BY q."Author"
    HAVING COUNT(qt."QuoteId") = 0
),
Authors AS (SELECT DISTINCT "Author" FROM "Quotes")
SELECT a."Author",
       a."Author" IN (SELECT "Author" FROM ByExcept)   AS "InExcept",
       a."Author" IN (SELECT "Author" FROM ByLeftJoin) AS "InLeftJoin",
       a."Author" IN (SELECT "Author" FROM Expected)   AS "Expected",
       (a."Author" IN (SELECT "Author" FROM ByExcept)) = (a."Author" IN (SELECT "Author" FROM Expected))
       AND (a."Author" IN (SELECT "Author" FROM ByLeftJoin)) = (a."Author" IN (SELECT "Author" FROM Expected))
                                                       AS "Match"
FROM Authors AS a
ORDER BY a."Author";

-- 5. Q2 (INTERSECT): authors in both classic and modern.
-- 5a. Category membership per author.
--     Expected: Einstein 1/1/1, Twain 1/1/0, Angelou 0/1/1, Confucius 1/0/0,
--               Marcus Aurelius 1/0/0, Oscar Wilde 0/0/1.
SELECT q."Author",
       MAX(c."Name" = 'classic')       AS "Classic",
       MAX(c."Name" = 'modern')        AS "Modern",
       MAX(c."Name" = 'inspirational') AS "Inspirational"
FROM "Quotes" AS q
LEFT JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
LEFT JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
GROUP BY q."Author"
ORDER BY q."Author";

-- 5b. Per author: in the INTERSECT answer? in the GROUP BY / HAVING answer? expected?
--     Expected: 6 rows, Match = 1 on every row; only Albert Einstein and Mark Twain have 1s.
WITH Expected("Author") AS (VALUES ('Albert Einstein'), ('Mark Twain')),
ByIntersect AS (
    SELECT q."Author" FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
    INTERSECT
    SELECT q."Author" FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
),
ByGroupBy AS (
    SELECT q."Author"
    FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" IN ('classic', 'modern')
    GROUP BY q."Author"
    HAVING COUNT(DISTINCT c."Name") = 2
),
Authors AS (SELECT DISTINCT "Author" FROM "Quotes")
SELECT a."Author",
       a."Author" IN (SELECT "Author" FROM ByIntersect) AS "InIntersect",
       a."Author" IN (SELECT "Author" FROM ByGroupBy)   AS "InGroupBy",
       a."Author" IN (SELECT "Author" FROM Expected)    AS "Expected",
       (a."Author" IN (SELECT "Author" FROM ByIntersect)) = (a."Author" IN (SELECT "Author" FROM Expected))
       AND (a."Author" IN (SELECT "Author" FROM ByGroupBy)) = (a."Author" IN (SELECT "Author" FROM Expected))
                                                        AS "Match"
FROM Authors AS a
ORDER BY a."Author";

-- 6. Q3 (UNION): combined distinct tags across classic and modern.
-- 6a. Per tag (all 9): used on a classic quote? on a modern quote? in the UNION answer?
--     in the SELECT DISTINCT answer? expected?
--     Expected: 9 rows, Match = 1 on every row. Union = courage, kindness, learning,
--     persistence, success, wisdom. Not in it: change (inspirational only), truth (no
--     category), humour (unused).
WITH Expected("Tag") AS (
    VALUES ('courage'), ('kindness'), ('learning'), ('persistence'), ('success'), ('wisdom')
),
TagCategory AS (
    SELECT t."Name" AS "Tag", c."Name" AS "Category"
    FROM "Tags" AS t
    JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
),
ByUnion AS (
    SELECT "Tag" FROM TagCategory WHERE "Category" = 'classic'
    UNION
    SELECT "Tag" FROM TagCategory WHERE "Category" = 'modern'
),
ByDistinct AS (
    SELECT DISTINCT "Tag" FROM TagCategory WHERE "Category" IN ('classic', 'modern')
)
SELECT t."Name" AS "Tag",
       (SELECT COUNT(*) FROM "QuoteTags" AS qt WHERE qt."TagId" = t."Id")                  AS "QuotesTagged",
       t."Name" IN (SELECT "Tag" FROM TagCategory WHERE "Category" = 'classic')            AS "InClassic",
       t."Name" IN (SELECT "Tag" FROM TagCategory WHERE "Category" = 'modern')             AS "InModern",
       t."Name" IN (SELECT "Tag" FROM ByUnion)                                             AS "InUnion",
       t."Name" IN (SELECT "Tag" FROM ByDistinct)                                          AS "InDistinct",
       t."Name" IN (SELECT "Tag" FROM Expected)                                            AS "Expected",
       (t."Name" IN (SELECT "Tag" FROM ByUnion)) = (t."Name" IN (SELECT "Tag" FROM Expected))
       AND (t."Name" IN (SELECT "Tag" FROM ByDistinct)) = (t."Name" IN (SELECT "Tag" FROM Expected))
                                                                                           AS "Match"
FROM "Tags" AS t
ORDER BY t."Name";

-- 6b. Counting rule and UNION versus UNION ALL. Expected:
--     ClassicTags 5, ModernTags 4, SharedTags 3, 5 + 4 - 3 = 6 = UnionRows;
--     UnionAllRawRows 14 (8 classic tag links + 6 modern tag links, duplicates kept).
WITH TagCategory AS (
    SELECT t."Name" AS "Tag", c."Name" AS "Category"
    FROM "Tags" AS t
    JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
),
Counts AS (
    SELECT
        (SELECT COUNT(DISTINCT "Tag") FROM TagCategory WHERE "Category" = 'classic') AS "ClassicTags",
        (SELECT COUNT(DISTINCT "Tag") FROM TagCategory WHERE "Category" = 'modern')  AS "ModernTags",
        (SELECT COUNT(*) FROM (SELECT DISTINCT "Tag" FROM TagCategory WHERE "Category" = 'classic') AS cl
          JOIN (SELECT DISTINCT "Tag" FROM TagCategory WHERE "Category" = 'modern') AS mo
            ON mo."Tag" = cl."Tag")                                                  AS "SharedTags"
),
UnionRows AS (
    SELECT COUNT(*) AS "UnionRows" FROM (
        SELECT "Tag" FROM TagCategory WHERE "Category" = 'classic'
        UNION
        SELECT "Tag" FROM TagCategory WHERE "Category" = 'modern')
),
UnionAllRows AS (
    SELECT COUNT(*) AS "UnionAllRawRows" FROM (
        SELECT "Tag" FROM TagCategory WHERE "Category" = 'classic'
        UNION ALL
        SELECT "Tag" FROM TagCategory WHERE "Category" = 'modern')
)
SELECT c."ClassicTags", c."ModernTags", c."SharedTags",
       c."ClassicTags" + c."ModernTags" - c."SharedTags" AS "ByCountingRule",
       u."UnionRows", ua."UnionAllRawRows",
       (c."ClassicTags" + c."ModernTags" - c."SharedTags") = u."UnionRows" AS "RuleHolds"
FROM Counts AS c, UnionRows AS u, UnionAllRows AS ua;
