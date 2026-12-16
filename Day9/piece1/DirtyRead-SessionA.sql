USE Day9ConcurrencyDb;
GO

BEGIN TRANSACTION;

-- Update Alice's balance without committing.
UPDATE dbo.Accounts
SET Balance = 0
WHERE AccountId = 1;

RAISERROR('Session A: Balance updated to 0 (uncommitted).', 0, 1) WITH NOWAIT;

WAITFOR DELAY '00:00:30';

-- Undo the change.
ROLLBACK TRANSACTION;

PRINT 'Session A: Transaction rolled back.';
GO

SELECT * FROM dbo.Accounts WHERE AccountId = 1;
GO