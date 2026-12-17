USE Day9ConcurrencyDb;
GO

SET DEADLOCK_PRIORITY LOW;

-- FIX: same transfer as Deadlock-SessionB.sql (100 from Bob to Alice),
-- but rows are locked in the SAME order as Session A: AccountId 1, then AccountId 2.
BEGIN TRANSACTION;

UPDATE dbo.Accounts SET Balance = Balance + 100 WHERE AccountId = 1;   -- locks row 1 (waits if A holds it)
RAISERROR('Session B: locked AccountId 1, waiting 10 s...', 0, 1) WITH NOWAIT;

WAITFOR DELAY '00:00:10';

UPDATE dbo.Accounts SET Balance = Balance - 100 WHERE AccountId = 2;   -- then row 2
RAISERROR('Session B: locked AccountId 2.', 0, 1) WITH NOWAIT;

COMMIT TRANSACTION;
RAISERROR('Session B: committed.', 0, 1) WITH NOWAIT;
GO

-- Safety net: never leave a transaction open.
IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
GO

SELECT AccountId, AccountName, Balance FROM dbo.Accounts WHERE AccountId IN (1, 2);
GO
