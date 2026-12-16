-- Day 8, Piece 1 - Steps 3 and 5: the test queries.
--
-- Run this file TWICE, without changing it:
--   1. before Indexes.sql  -> numbers without any index ("before")
--   2. after  Indexes.sql  -> numbers with the indexes  ("after")
--
-- SET STATISTICS IO ON   prints the "logical reads" of each query: the number of 8 KB pages
--                        SQL Server had to read. Fewer pages = less work.
-- SET STATISTICS XML ON  returns the ACTUAL execution plan of each query (what SQL Server
--                        really did). In SSMS you get the same with "Include Actual Execution
--                        Plan" (Ctrl+M).

USE Day8IndexingDb;
GO

SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS XML ON;
GO

-- Part 1: reads -----------------------------------------------------------------------------

-- Query 1 - clustered index (RecordId): find one sale by its number.
SELECT RecordId, CustomerId, OrderDate, TotalAmount
FROM dbo.SalesRecords
WHERE RecordId = 50000;

-- Query 2 - non-clustered index on CustomerId: all sales of one customer (20 rows).
SELECT RecordId, CustomerId, OrderDate, TotalAmount
FROM dbo.SalesRecords
WHERE CustomerId = 1234;

-- Query 3 - non-clustered index on OrderDate: all sales of one day (137 rows).
SELECT OrderDate, TotalAmount
FROM dbo.SalesRecords
WHERE OrderDate = '2024-06-01';
GO

SET STATISTICS XML OFF;
GO

-- Part 2: writes ----------------------------------------------------------------------------
-- Indexes make reads faster but writes slower: every insert must also be added to every index.
-- We insert 10,000 new rows and measure the work (logical reads) and the transaction log
-- written. ROLLBACK then undoes the insert, so the table keeps its 100,000 rows.

-- The 10,000 new rows are prepared first, in a temporary table, so that preparing them is not
-- part of the measurement. They are copies of rows 1..10,000 with new RecordIds 100,001..110,000.
DROP TABLE IF EXISTS #NewRows;
SELECT RecordId + 100000 AS RecordId, CustomerId, ProductId, OrderDate, Quantity, UnitPrice, TotalAmount, Region
INTO #NewRows
FROM dbo.SalesRecords
WHERE RecordId <= 10000;
GO

BEGIN TRANSACTION;

SET STATISTICS XML ON;   -- also capture the plan of the INSERT
INSERT INTO dbo.SalesRecords (RecordId, CustomerId, ProductId, OrderDate, Quantity, UnitPrice, TotalAmount, Region)
SELECT RecordId, CustomerId, ProductId, OrderDate, Quantity, UnitPrice, TotalAmount, Region
FROM #NewRows;
SET STATISTICS XML OFF;

-- Bytes of transaction log written by this transaction so far (= by the INSERT).
SELECT database_transaction_log_bytes_used AS InsertLogBytes
FROM sys.dm_tran_database_transactions
WHERE transaction_id = CURRENT_TRANSACTION_ID()
  AND database_id = DB_ID();

ROLLBACK TRANSACTION;
GO

SET STATISTICS IO OFF;
GO

-- The rollback removed the 10,000 test rows again: this must show 100000.
SELECT COUNT(*) AS RowsAfterRollback FROM dbo.SalesRecords;
GO
