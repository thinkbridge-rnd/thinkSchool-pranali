USE Day9ConcurrencyDb;
GO

-- Update Alice's balance. The statement commits automatically.
UPDATE dbo.Accounts
SET Balance = 500
WHERE AccountId = 1;

RAISERROR('Session A: Updated balance to 500 and committed.', 0, 1) WITH NOWAIT;
GO