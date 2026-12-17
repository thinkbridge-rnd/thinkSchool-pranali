USE Day9ConcurrencyDb;
GO

-- Insert a NEW account inside the range that Session B is counting (AccountId 1 to 10).
-- The statement commits automatically.
INSERT INTO dbo.Accounts (AccountId, AccountName, Balance)
VALUES (4, 'David', 2500.00);

RAISERROR('Session A: Inserted AccountId 4 and committed.', 0, 1) WITH NOWAIT;
GO
