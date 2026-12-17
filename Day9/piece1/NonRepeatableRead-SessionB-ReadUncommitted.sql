USE Day9ConcurrencyDb;
GO

SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

BEGIN TRANSACTION;

-- First read.
SELECT Balance AS FirstRead
FROM dbo.Accounts
WHERE AccountId = 1;

-- Wait for Session A to update and commit.
WAITFOR DELAY '00:00:35';

-- Second read.
SELECT Balance AS SecondRead
FROM dbo.Accounts
WHERE AccountId = 1;

COMMIT TRANSACTION;
GO