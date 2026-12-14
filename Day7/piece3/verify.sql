-- Day 7, Piece 3: independent checks of set-operations.sql.
-- Every statement is a SELECT; the database is not changed.

PRAGMA foreign_keys = ON;

-- 1. Base data and row counts.
--    Expected: 31 quotes, 12 authors, 9 tags, 38 quote-tag links, 3 categories, 20 quote-category links.
SELECT
    (SELECT COUNT(*) FROM "Quotes")                 AS "Quotes",
    (SELECT COUNT(DISTINCT "Author") FROM "Quotes") AS "Authors",
    (SELECT COUNT(*) FROM "Tags")                   AS "Tags",
    (SELECT COUNT(*) FROM "QuoteTags")              AS "QuoteTags",
    (SELECT COUNT(*) FROM "Categories")             AS "Categories",
    (SELECT COUNT(*) FROM "QuoteCategories")        AS "QuoteCategories";

-- 2. Integrity. Expected: enforcement 1, 0 broken foreign keys, 0 duplicate links.
SELECT
    (SELECT "foreign_keys" FROM pragma_foreign_keys)  AS "ForeignKeysEnforced",
    (SELECT COUNT(*) FROM pragma_foreign_key_check)   AS "BrokenForeignKeys",
    (SELECT COUNT(*) - COUNT(DISTINCT "QuoteId" || '-' || "TagId") FROM "QuoteTags")             AS "DuplicateQuoteTags",
    (SELECT COUNT(*) - COUNT(DISTINCT "QuoteId" || '-' || "CategoryId") FROM "QuoteCategories") AS "DuplicateQuoteCategories";

-- 3a. Q1 edge cases: tagged and untagged quotes per author, for the authors that matter.
--     Expected: Franklin 0 tagged / 1 untagged, Lao Tzu 0 / 1, Twain 3 / 1.
SELECT q."Author",
       SUM(q."Id" IN (SELECT "QuoteId" FROM "QuoteTags"))     AS "TaggedQuotes",
       SUM(q."Id" NOT IN (SELECT "QuoteId" FROM "QuoteTags")) AS "UntaggedQuotes"
FROM "Quotes" AS q
WHERE q."Author" IN ('Benjamin Franklin', 'Lao Tzu', 'Mark Twain')
GROUP BY q."Author"
ORDER BY q."Author";

-- 3b. Q1 cross-check WITHOUT set operators in the method: LEFT JOIN + GROUP BY + HAVING.
--     Compared with the EXCEPT answer in both directions. Expected: 2 authors, 0 and 0.
WITH ByExcept AS (
    SELECT q."Author" FROM "Quotes" AS q
    EXCEPT
    SELECT q."Author" FROM "Quotes" AS q JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
),
ByJoin AS (
    SELECT q."Author"
    FROM "Quotes" AS q
    LEFT JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
    GROUP BY q."Author"
    HAVING COUNT(qt."TagId") = 0
)
SELECT
    (SELECT COUNT(*) FROM ByJoin) AS "AuthorsByJoin",
    (SELECT COUNT(*) FROM (SELECT * FROM ByExcept EXCEPT SELECT * FROM ByJoin) AS sub) AS "OnlyInExcept",
    (SELECT COUNT(*) FROM (SELECT * FROM ByJoin EXCEPT SELECT * FROM ByExcept) AS sub) AS "OnlyInJoin";

-- 4a. Q2 membership: classic, modern and inspirational quotes per author (authors in any list).
SELECT q."Author",
       SUM(c."Name" = 'classic')       AS "Classic",
       SUM(c."Name" = 'modern')        AS "Modern",
       SUM(c."Name" = 'inspirational') AS "Inspirational"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
GROUP BY q."Author"
ORDER BY q."Author";

-- 4b. Q2 cross-check: GROUP BY author, keep those with BOTH classic and modern.
--     Compared with the INTERSECT answer in both directions. Expected: 3 authors, 0 and 0.
WITH ByIntersect AS (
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
ByGroup AS (
    SELECT q."Author"
    FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" IN ('classic', 'modern')
    GROUP BY q."Author"
    HAVING COUNT(DISTINCT c."Name") = 2
)
SELECT
    (SELECT COUNT(*) FROM ByGroup) AS "AuthorsByGroup",
    (SELECT COUNT(*) FROM (SELECT * FROM ByIntersect EXCEPT SELECT * FROM ByGroup) AS sub) AS "OnlyInIntersect",
    (SELECT COUNT(*) FROM (SELECT * FROM ByGroup EXCEPT SELECT * FROM ByIntersect) AS sub) AS "OnlyInGroup";

-- 5. Q3 cross-check: SELECT DISTINCT with IN ('classic', 'modern').
--    Compared with the UNION answer in both directions. Expected: 7 tags, 0 and 0.
WITH ClassicTags AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
),
ModernTags AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
),
ByUnion AS (
    SELECT "Tag" FROM ClassicTags UNION SELECT "Tag" FROM ModernTags
),
ByDistinct AS (
    SELECT DISTINCT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" IN ('classic', 'modern')
)
SELECT
    (SELECT COUNT(*) FROM ByDistinct) AS "TagsByDistinct",
    (SELECT COUNT(*) FROM (SELECT * FROM ByUnion EXCEPT SELECT * FROM ByDistinct) AS sub) AS "OnlyInUnion",
    (SELECT COUNT(*) FROM (SELECT * FROM ByDistinct EXCEPT SELECT * FROM ByUnion) AS sub) AS "OnlyInDistinct";

-- 6a. Q3 counting rule: |classic ∪ modern| = |classic| + |modern| - |classic ∩ modern|.
--     Expected: 5, 6, 4, 7, rule holds (1).
WITH ClassicRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
),
ModernRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
),
Counts AS (
    SELECT
        (SELECT COUNT(DISTINCT "Tag") FROM ClassicRows) AS "ClassicTags",
        (SELECT COUNT(DISTINCT "Tag") FROM ModernRows)  AS "ModernTags",
        (SELECT COUNT(*) FROM (SELECT "Tag" FROM ClassicRows INTERSECT SELECT "Tag" FROM ModernRows) AS sub) AS "InBoth",
        (SELECT COUNT(*) FROM (SELECT "Tag" FROM ClassicRows UNION SELECT "Tag" FROM ModernRows) AS sub)     AS "UnionCount"
)
SELECT *, ("UnionCount" = "ClassicTags" + "ModernTags" - "InBoth") AS "RuleHolds"
FROM Counts;

-- 6b. UNION vs UNION ALL: UNION ALL keeps the duplicates that UNION removes.
--     Expected: 11 rows (5 + 6) when the two distinct lists are stacked with UNION ALL,
--     versus 7 with UNION. ExpectedFromParts recomputes 5 + 6 separately as a cross-check.
--     The count runs at the top level on purpose: in this SQLite build (3.49.1), the same
--     COUNT(*) over a UNION ALL of CTE-based SELECT DISTINCTs, written as a scalar
--     subquery in a SELECT list, returned 18 (the DISTINCT arms were ignored).
WITH ClassicRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
),
ModernRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
)
SELECT COUNT(*) AS "UnionAllOfDistinctLists",
       (SELECT COUNT(DISTINCT "Tag") FROM ClassicRows) + (SELECT COUNT(DISTINCT "Tag") FROM ModernRows) AS "ExpectedFromParts"
FROM (SELECT DISTINCT "Tag" FROM ClassicRows
      UNION ALL
      SELECT DISTINCT "Tag" FROM ModernRows) AS sub;

-- 6c. Raw tag rows (one per quote-tag pair) before any de-duplication.
--     Expected: 10 classic + 8 modern = 18.
WITH ClassicRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
),
ModernRows AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
)
SELECT (SELECT COUNT(*) FROM ClassicRows) AS "ClassicRawRows",
       (SELECT COUNT(*) FROM ModernRows)  AS "ModernRawRows",
       COUNT(*)                           AS "UnionAllOfRawRows"
FROM (SELECT "Tag" FROM ClassicRows UNION ALL SELECT "Tag" FROM ModernRows) AS sub;

-- 7. No leaks from the 'inspirational' list or unused tags.
--    Expected: 0, 0, 0.
--    CourageInQ3:    'courage' is only on non-classic/non-modern quotes, so it must not appear.
--    HumourInQ3:     'humour' is on no quote at all.
--    ConfuciusInQ2:  Confucius is in classic + inspirational, not modern.
WITH Q3 AS (
    SELECT t."Name" AS "Tag" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
    UNION
    SELECT t."Name" FROM "Tags" AS t
    JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
),
Q2 AS (
    SELECT q."Author" FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'classic'
    INTERSECT
    SELECT q."Author" FROM "Quotes" AS q
    JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
    JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
    WHERE c."Name" = 'modern'
)
SELECT
    (SELECT COUNT(*) FROM Q3 WHERE "Tag" = 'courage')       AS "CourageInQ3",
    (SELECT COUNT(*) FROM Q3 WHERE "Tag" = 'humour')        AS "HumourInQ3",
    (SELECT COUNT(*) FROM Q2 WHERE "Author" = 'Confucius') AS "ConfuciusInQ2";
