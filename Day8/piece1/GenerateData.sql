-- Day 8, Piece 1 - Step 2: fill dbo.SalesRecords with 100,000 sample rows.
--
-- GENERATE_SERIES(1, 100000) returns the numbers 1 to 100,000 (SQL Server 2022).
-- Every column is calculated from that number n, so the data is the same every time
-- the script runs (no random values). That makes the before/after comparison fair.

USE Day8IndexingDb;
GO

SET NOCOUNT ON;

TRUNCATE TABLE dbo.SalesRecords;

INSERT INTO dbo.SalesRecords (RecordId, CustomerId, ProductId, OrderDate, Quantity, UnitPrice, TotalAmount, Region)
SELECT
    n.value                                                    AS RecordId,     -- 1 .. 100,000
    n.value % 5000 + 1                                         AS CustomerId,   -- 5,000 customers, 20 sales each
    n.value % 200 + 1                                          AS ProductId,    -- 200 products
    DATEADD(DAY, n.value % 730, CAST('2024-01-01' AS DATE))    AS OrderDate,    -- 730 days (2024-01-01 .. 2025-12-30)
    n.value % 10 + 1                                           AS Quantity,     -- 1 .. 10
    n.value % 500 + 10                                         AS UnitPrice,    -- 10.00 .. 509.00
    (n.value % 10 + 1) * (n.value % 500 + 10)                  AS TotalAmount,
    CHOOSE(n.value % 4 + 1, 'North', 'South', 'East', 'West') AS Region
FROM GENERATE_SERIES(1, 100000) AS n;
GO

-- Quick check of what was loaded.
SELECT COUNT(*)                   AS TotalRows,
       COUNT(DISTINCT CustomerId) AS Customers,
       MIN(OrderDate)             AS FirstOrderDate,
       MAX(OrderDate)             AS LastOrderDate
FROM dbo.SalesRecords;
GO
