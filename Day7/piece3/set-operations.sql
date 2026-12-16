-- Day 7, Piece 3: set operations on the Quotes API database.
-- Database: Day7/QuotesApi/quotes.db, after tags-and-categories.sql has been run.
-- Read-only: three SELECT statements.
-- EXCEPT, INTERSECT and UNION compare whole rows and return DISTINCT rows,
-- so each author or tag appears at most once in a result.

-- Q1 (EXCEPT): authors who have quotes but no tagged quote.
--     All authors, minus every author with at least one tagged quote.
--     An author with some tagged and some untagged quotes is removed (has a tag).
--     Expected: Marcus Aurelius, Oscar Wilde.
SELECT q."Author"
FROM "Quotes" AS q
EXCEPT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteTags" AS qt ON qt."QuoteId" = q."Id"
ORDER BY "Author";

-- Q2 (INTERSECT): authors with at least one 'classic' quote AND at least one 'modern' quote.
--     The two quotes may be different quotes, or one quote in both categories.
--     Expected: Albert Einstein, Mark Twain.
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
INTERSECT
SELECT q."Author"
FROM "Quotes" AS q
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = q."Id"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Author";

-- Q3 (UNION): the combined distinct list of tags used on 'classic' quotes and on 'modern' quotes.
--     UNION removes duplicates, so a tag used in both categories appears once.
--     Expected: courage, kindness, learning, persistence, success, wisdom (6).
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'classic'
UNION
SELECT t."Name" AS "Tag"
FROM "Tags" AS t
JOIN "QuoteTags" AS qt       ON qt."TagId" = t."Id"
JOIN "QuoteCategories" AS qc ON qc."QuoteId" = qt."QuoteId"
JOIN "Categories" AS c       ON c."Id" = qc."CategoryId"
WHERE c."Name" = 'modern'
ORDER BY "Tag";
