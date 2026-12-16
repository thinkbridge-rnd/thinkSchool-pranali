USE Day9ConcurrencyDb;
GO

-- Reset the table so every experiment starts with clean data.
IF OBJECT_ID('dbo.Accounts', 'U') IS NOT NULL
    DROP TABLE dbo.Accounts;
GO

-- Create the Accounts table.
CREATE TABLE dbo.Accounts
(
    AccountId INT PRIMARY KEY,
    AccountName NVARCHAR(50) NOT NULL,
    Balance DECIMAL(10,2) NOT NULL
);
GO

-- Insert three sample accounts.
INSERT INTO dbo.Accounts (AccountId, AccountName, Balance)
VALUES
    (1, 'Alice', 1000.00),
    (2, 'Bob', 1500.00),
    (3, 'Charlie', 2000.00);
GO

-- Verify the initial data.
SELECT * FROM dbo.Accounts ORDER BY AccountId;
GO