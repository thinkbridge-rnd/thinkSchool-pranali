USE Day9ConcurrencyDb;
GO

-- Session A moves 100 from Alice (1) to Bob (2).
-- Lock order: AccountId 1, then AccountId 2.
BEGIN TRANSACTION;

UPDATE dbo.Accounts SET Balance = Balance - 100 WHERE AccountId = 1;   -- locks row 1
RAISERROR('Session A: locked AccountId 1, waiting 10 s...', 0, 1) WITH NOWAIT;

WAITFOR DELAY '00:00:10';

UPDATE dbo.Accounts SET Balance = Balance + 100 WHERE AccountId = 2;   -- then needs row 2
RAISERROR('Session A: locked AccountId 2.', 0, 1) WITH NOWAIT;

COMMIT TRANSACTION;
RAISERROR('Session A: committed.', 0, 1) WITH NOWAIT;
GO

-- Safety net: never leave a transaction open.
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
GO

SELECT AccountId, AccountName, Balance FROM dbo.Accounts WHERE AccountId IN (1, 2);
GO
