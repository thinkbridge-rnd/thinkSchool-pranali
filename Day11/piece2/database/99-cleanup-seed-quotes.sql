/*
    Day 11 - Task 1: remove the seed data again.

    Deletes a quote only if BOTH are true:
      - CreatedByUserId is the seed marker 'day11-seed', and
      - CreatedAt, Author and Text equal one of the 50,000 rows 01-seed-quotes.sql creates.
    dbo.Users, quotes created through the API and every other table are not changed.
    If any collection still points to a seeded quote, it stops and deletes nothing.
    Inside the transaction it counts the other quotes and the users before and after the delete,
    and rolls everything back if either number changed.

    How to run (SSMS): open this file, choose Day11OptimizationDb in the database box, press F5.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;   -- any error rolls back the whole transaction

IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to clean up: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

IF OBJECT_ID(N'dbo.Quotes', N'U') IS NULL
BEGIN
    THROW 50003, N'dbo.Quotes does not exist. Nothing to clean up.', 1;
END;

DECLARE @Marker  nvarchar(128) = N'day11-seed';
DECLARE @Deleted int = 0;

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

BEGIN TRANSACTION;

    -- One seed or cleanup run at a time.
    EXEC sp_getapplock @Resource = N'Day11Seed', @LockMode = N'Exclusive', @LockOwner = N'Transaction';

    -- CollectionItems.QuoteId has no foreign key to Quotes, so deleting a quote that a collection
    -- still lists would leave that collection pointing at a missing quote. Refuse instead.
    IF EXISTS (SELECT 1
               FROM dbo.CollectionItems AS ci
               JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId
               WHERE q.CreatedByUserId = @Marker)
    BEGIN
        THROW 50005, N'Some collections contain seeded quotes. Remove those collection items first; nothing was deleted.', 1;
    END;

    DECLARE @OtherQuotesBefore int = (SELECT COUNT(*) FROM dbo.Quotes
                                       WHERE CreatedByUserId IS NULL OR CreatedByUserId <> @Marker);
    DECLARE @UsersBefore int = (SELECT COUNT(*) FROM dbo.Users);

    DELETE q
    FROM dbo.Quotes AS q
    JOIN #Expected AS e
      ON  e.CreatedAt = q.CreatedAt
      AND e.Author    = q.Author
      AND e.Text      = q.Text
    WHERE q.CreatedByUserId = @Marker;

    SET @Deleted = @@ROWCOUNT;

    IF (SELECT COUNT(*) FROM dbo.Quotes WHERE CreatedByUserId IS NULL OR CreatedByUserId <> @Marker) <> @OtherQuotesBefore
       OR (SELECT COUNT(*) FROM dbo.Users) <> @UsersBefore
    BEGIN
        THROW 50006, N'Other application data changed during cleanup; everything was rolled back.', 1;
    END;

COMMIT TRANSACTION;

-- Report. Expect DeletedThisRun = 50000 (0 on a second run), RemainingMarkedQuotes = 0,
-- OtherQuotes and Users unchanged.
SELECT  @Deleted                                                                  AS DeletedThisRun,
        (SELECT COUNT(*) FROM dbo.Quotes WHERE CreatedByUserId = @Marker)         AS RemainingMarkedQuotes,
        (SELECT COUNT(*) FROM dbo.Quotes
           WHERE CreatedByUserId IS NULL OR CreatedByUserId <> @Marker)           AS OtherQuotes,
        (SELECT COUNT(*) FROM dbo.Users)                                          AS Users;

DROP TABLE #Expected;
