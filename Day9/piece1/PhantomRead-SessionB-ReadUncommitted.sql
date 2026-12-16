USE Day9ConcurrencyDb;
GO

SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

BEGIN TRANSACTION;

-- First read: count the accounts in the range.
SELECT COUNT(*) AS FirstCount
FROM dbo.Accounts
WHERE AccountId BETWEEN 1 AND 10;

-- Wait for Session A to insert a new account in the range.
WAITFOR DELAY '00:00:35';

-- Second read: the same query again.
SELECT COUNT(*) AS SecondCount
FROM dbo.Accounts
WHERE AccountId BETWEEN 1 AND 10;

COMMIT TRANSACTION;
GO
