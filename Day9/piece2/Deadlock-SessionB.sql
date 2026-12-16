USE Day9ConcurrencyDb;
GO

-- Ask SQL Server to choose this session as the victim if a deadlock happens.
SET DEADLOCK_PRIORITY LOW;

-- Session B moves 100 from Bob (2) to Alice (1).
-- Lock order: AccountId 2, then AccountId 1  (the OPPOSITE of Session A -> deadlock).
BEGIN TRANSACTION;

UPDATE dbo.Accounts SET Balance = Balance - 100 WHERE AccountId = 2;   -- locks row 2
RAISERROR('Session B: locked AccountId 2, waiting 10 s...', 0, 1) WITH NOWAIT;

WAITFOR DELAY '00:00:10';

UPDATE dbo.Accounts SET Balance = Balance + 100 WHERE AccountId = 1;   -- then needs row 1
RAISERROR('Session B: locked AccountId 1.', 0, 1) WITH NOWAIT;

COMMIT TRANSACTION;
RAISERROR('Session B: committed.', 0, 1) WITH NOWAIT;
GO

-- Safety net: never leave a transaction open.
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
GO

SELECT AccountId, AccountName, Balance FROM dbo.Accounts WHERE AccountId IN (1, 2);
GO
