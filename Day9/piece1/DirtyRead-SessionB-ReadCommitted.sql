USE Day9ConcurrencyDb;
GO

-- Demonstrate dirty read.
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

BEGIN TRANSACTION;

SELECT
    AccountId,
    AccountName,
    Balance
FROM dbo.Accounts
WHERE AccountId = 1;

COMMIT TRANSACTION;
GO