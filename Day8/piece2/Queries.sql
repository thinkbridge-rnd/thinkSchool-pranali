-- Day 8, Piece 2 - Steps 3 and 5: the test query.
--
-- Run this file TWICE, without changing it:
--   1. before Indexes.sql  -> index on CustomerId WITHOUT included columns ("before")
--   2. after  Indexes.sql  -> the same index WITH OrderDate and TotalAmount included ("after")
--
-- SET STATISTICS IO ON   prints the "logical reads": the number of 8 KB pages SQL Server read.
-- SET STATISTICS XML ON  returns the ACTUAL execution plan (what SQL Server really did).
--                        In SSMS: "Include Actual Execution Plan" (Ctrl+M) shows the same.
-- No index hint is used: SQL Server chooses the plan by itself both times.

USE Day8IndexingDb;
GO

SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS XML ON;
GO

-- All sales of customer 1234 (20 rows).
-- CustomerId is the index key; RecordId is the clustered key, which every non-clustered index
-- carries. OrderDate and TotalAmount are the two "extra" columns: they decide whether the index
-- covers the query.
SELECT RecordId, CustomerId, OrderDate, TotalAmount
FROM dbo.SalesRecordsCovering
WHERE CustomerId = 1234;
GO

SET STATISTICS XML OFF;
SET STATISTICS IO OFF;
GO
