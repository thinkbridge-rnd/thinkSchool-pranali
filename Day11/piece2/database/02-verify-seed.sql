/*
    Day 11 - Task 1: read-only checks of the seed data.

    Changes nothing in the database (the only thing it creates is the session's temporary table #Expected).
    Each check returns its own result grid; the expected values are written next to each query.

    How to run (SSMS): open this file, choose Day11OptimizationDb in the database box, press F5.
*/
SET NOCOUNT ON;

IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

IF OBJECT_ID(N'dbo.Quotes', N'U') IS NULL
BEGIN
    THROW 50003, N'dbo.Quotes does not exist. Start the Day 11 API once so it applies the migrations.', 1;
END;

DECLARE @Marker nvarchar(128) = N'day11-seed';

-- ===== Expected data: keep this block identical in 01-seed, 02-verify and 99-cleanup =====
-- Every value depends only on the author number n (1-100) and the quote number q (1-500),
-- so every run produces the same 50,000 rows. CreatedAt is unique by construction
-- (base + ((q - 1) * 100 + (n - 1)) minutes); the primary key fails loudly if it ever is not.
DROP TABLE IF EXISTS #Expected;
CREATE TABLE #Expected
(
    CreatedAt datetimeoffset NOT NULL PRIMARY KEY,
    Author    nvarchar(100)  NOT NULL,
    Text      nvarchar(400)  NOT NULL
);

INSERT INTO #Expected (CreatedAt, Author, Text)
SELECT  DATEADD(MINUTE, (q.value - 1) * 100 + (n.value - 1),
                CAST('2026-11-01T00:00:00+00:00' AS datetimeoffset)),
        a.Author,
        CONCAT(N'Quote ', RIGHT(CONCAT(N'000', q.value), 4), N' by ', a.Author, N'. ',
               N'Measure what matters, change one thing at a time, and measure again before trusting any improvement.')
FROM GENERATE_SERIES(1, 100) AS n
CROSS APPLY (SELECT CONCAT(N'Author ', RIGHT(CONCAT(N'00', n.value), 3)) AS Author) AS a
CROSS JOIN GENERATE_SERIES(1, 500) AS q;
-- ===== End of expected data =====

-- Check 1: 100 authors with exactly 500 quotes each.
-- Expect: Authors = 100, MinQuotesPerAuthor = 500, MaxQuotesPerAuthor = 500.
SELECT  N'1. Distribution'       AS [Check],
        COUNT(*)                 AS Authors,
        MIN(QuoteCount)          AS MinQuotesPerAuthor,
        MAX(QuoteCount)          AS MaxQuotesPerAuthor
FROM
(
    SELECT CAST(Author AS nvarchar(100)) AS Author, COUNT(*) AS QuoteCount
    FROM dbo.Quotes
    WHERE CreatedByUserId = @Marker
    GROUP BY CAST(Author AS nvarchar(100))
) AS perAuthor;

-- Check 2: the content is exactly the expected data (compares values, never Id).
-- Expect: MissingRows = 0, UnexpectedRows = 0, DuplicateCreatedAt = 0.
SELECT  N'2. Content'            AS [Check],
        (SELECT COUNT(*) FROM #Expected AS e
          WHERE NOT EXISTS (SELECT 1 FROM dbo.Quotes AS q
                             WHERE q.CreatedByUserId = @Marker
                               AND q.CreatedAt = e.CreatedAt
                               AND q.Author    = e.Author
                               AND q.Text      = e.Text))           AS MissingRows,
        (SELECT COUNT(*) FROM dbo.Quotes AS q
          WHERE q.CreatedByUserId = @Marker
            AND NOT EXISTS (SELECT 1 FROM #Expected AS e
                             WHERE e.CreatedAt = q.CreatedAt
                               AND e.Author    = q.Author
                               AND e.Text      = q.Text))           AS UnexpectedRows,
        (SELECT COUNT(*) FROM (SELECT CreatedAt FROM dbo.Quotes
                                WHERE CreatedByUserId = @Marker
                                GROUP BY CreatedAt
                                HAVING COUNT(*) > 1) AS d)          AS DuplicateCreatedAt;

-- Check 3: the 3 latest quotes of one author (what the slow endpoint will return for it).
-- Expect: Quote 0500, Quote 0499, Quote 0498 by Author 001, newest first.
SELECT TOP (3)
        N'3. Latest for Author 001' AS [Check],
        Id, Author, CreatedAt, LEFT(Text, 30) AS TextStart
FROM dbo.Quotes
WHERE Author = N'Author 001'
ORDER BY CreatedAt DESC, Id DESC;

-- Check 4: existing application data is still there.
-- Expect: your 1 seed user; OtherQuotes = the number of quotes created through the API (0 so far).
SELECT  N'4. Users'              AS [Check], Id, Email, Scopes
FROM dbo.Users;

SELECT  N'4. Other quotes'       AS [Check],
        COUNT(*)                 AS OtherQuotes
FROM dbo.Quotes
WHERE CreatedByUserId IS NULL OR CreatedByUserId <> @Marker;

-- Check 5: dbo.Quotes has only its primary key; there is no index on Author (intentional).
-- Expect: one row, PK_Quotes, CLUSTERED.
SELECT  N'5. Indexes'            AS [Check], name, type_desc
FROM sys.indexes
WHERE object_id = OBJECT_ID(N'dbo.Quotes');

-- Check 6: table size, needed later to read logical reads (8 KB per page).
-- Expect: rows = 50,000 plus any API quotes; note "data" and "reserved".
EXEC sp_spaceused N'dbo.Quotes';

DROP TABLE #Expected;
