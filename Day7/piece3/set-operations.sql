-- Day 7, Piece 3: three business questions answered with set operators (SQLite).
-- Run against quotes-day7-piece3.db (Piece 1 seed + tags-and-categories.sql).

-- Q1 (EXCEPT): authors with quotes but no tags.
--    All authors, minus every author who has at least one tagged quote.
SELECT q."Author"
FROM "Quotes" AS q
EXCEPT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
ORDER BY "Author";

-- Q2 (INTERSECT): authors present in both the 'classic' and 'modern' sets.
--    Authors with a classic quote, kept only if they also have a modern quote.
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
INTERSECT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Author";

-- Q3 (UNION): the combined distinct tag list across the 'classic' and 'modern' categories.
--    Tags used on classic quotes, plus tags used on modern quotes; UNION removes duplicates.
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
UNION
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Tag";
