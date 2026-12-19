/*
    Day 11 - Task 1: seed data for profiling the slow endpoint.

    Inserts 100 authors x 500 quotes = 50,000 rows into dbo.Quotes of Day11OptimizationDb.

    Safe to run again:
      - first run:        inserts 50,000 rows
      - every later run:  checks that the 50,000 rows are exactly as expected and inserts nothing
      - damaged data:     stops with an error and changes nothing (run 99-cleanup-seed-quotes.sql, then seed again)

    It only INSERTs. It never updates or deletes, and never touches dbo.Users or quotes created
    through the API.

    It does not create indexes. The table and its indexes come from the EF Core migrations that the
    API applies at startup. In Piece 2 the composite index IX_Quotes_Author_CreatedAt_Id
    (Author ASC, CreatedAt DESC, Id DESC, with Text included) is created by the migration
    BoundAuthorAndIndexAuthorQuotes, not by this script. 02-verify-seed.sql, check 5, verifies it.

    How to run (SSMS): open this file, choose Day11OptimizationDb in the database box, press F5.
    The script has no USE statement on purpose: you choose the database, the guard checks it.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;   -- any error rolls back the whole transaction

-- Guard 1: only Day11OptimizationDb.
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to seed: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

-- Guard 2: GENERATE_SERIES needs compatibility level 160 (SQL Server 2022).
-- On a lower level SQL Server may already refuse to compile the batch; either way nothing is changed.
IF (SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()) < 160
BEGIN
    THROW 50002, N'Compatibility level 160 is required (GENERATE_SERIES).', 1;
END;

-- Guard 3: the tables are created by the API's EF Core migrations.
IF OBJECT_ID(N'dbo.Quotes', N'U') IS NULL
BEGIN
    THROW 50003, N'dbo.Quotes does not exist. Start the Day 11 API once so it applies the migrations.', 1;
END;

DECLARE @Marker   nvarchar(128) = N'day11-seed';   -- CreatedByUserId of every seeded quote (no foreign key on this column)
DECLARE @Inserted int = 0;
DECLARE @Start    datetime2(3) = SYSUTCDATETIME();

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

    -- One seed or cleanup run at a time: a second run waits here until the first commits.
    EXEC sp_getapplock @Resource = N'Day11Seed', @LockMode = N'Exclusive', @LockOwner = N'Transaction';

    DECLARE @Existing int = (SELECT COUNT(*) FROM dbo.Quotes WHERE CreatedByUserId = @Marker);

    IF @Existing = 0
    BEGIN
        -- No ORDER BY: the logical data set does not depend on insertion order.
        INSERT INTO dbo.Quotes (Author, Text, CreatedByUserId, CreatedAt)
        SELECT Author, Text, @Marker, CreatedAt
        FROM #Expected;

        SET @Inserted = @@ROWCOUNT;
    END
    ELSE
    BEGIN
        -- Already seeded: accept it only if it is exactly the expected data.
        -- The join matches on CreatedAt (an ordinary, hashable type); Author and Text are
        -- compared as an extra condition only. (Text is nvarchar(max) in dbo.Quotes.)
        DECLARE @Matched int, @DistinctMatched int;

        SELECT  @Matched         = COUNT(*),
                @DistinctMatched = COUNT(DISTINCT e.CreatedAt)
        FROM dbo.Quotes AS q
        JOIN #Expected AS e
          ON  e.CreatedAt = q.CreatedAt
          AND e.Author    = q.Author
          AND e.Text      = q.Text
        WHERE q.CreatedByUserId = @Marker;

        IF @Existing <> 50000 OR @Matched <> 50000 OR @DistinctMatched <> 50000
        BEGIN
            THROW 50004, N'Existing seed rows do not match the expected data. Run 99-cleanup-seed-quotes.sql, then seed again.', 1;
        END;
    END;

COMMIT TRANSACTION;

-- Report: one row.
SELECT  @Inserted                                                                     AS InsertedThisRun,
        (SELECT COUNT(*) FROM dbo.Quotes WHERE CreatedByUserId = @Marker)             AS SeedQuotes,
        (SELECT COUNT(DISTINCT CAST(Author AS nvarchar(100)))
           FROM dbo.Quotes WHERE CreatedByUserId = @Marker)                           AS SeedAuthors,
        (SELECT COUNT(*) FROM dbo.Quotes
           WHERE CreatedByUserId IS NULL OR CreatedByUserId <> @Marker)               AS OtherQuotes,
        (SELECT COUNT(*) FROM dbo.Quotes)                                             AS TotalQuotes,
        (SELECT COUNT(*) FROM dbo.Users)                                              AS Users,
        DATEDIFF(MILLISECOND, @Start, SYSUTCDATETIME())                               AS ElapsedMs;

DROP TABLE #Expected;
