USE Day9ConcurrencyDb;
GO

-- Demonstrate dirty read.
SET TRANSACTION ISOLATION LEVEL REPEATABLE READ;

BEGIN TRANSACTION;

SELECT
    AccountId,
    AccountName,
    Balance
FROM dbo.Accounts
WHERE AccountId = 1;

COMMIT TRANSACTION;
GO