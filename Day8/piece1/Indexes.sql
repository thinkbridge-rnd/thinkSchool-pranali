-- Day 8, Piece 1 - Step 4: create the indexes.
-- Run this AFTER the first ("before") run of Queries.sql.

USE Day8IndexingDb;
GO

-- 1. Clustered index on RecordId.
--    A table can have only ONE clustered index, because it decides the order in which the
--    rows themselves are stored. Declaring RecordId as the PRIMARY KEY CLUSTERED creates it.
--    RecordId is a good key: it is small (4 bytes), unique, never changes, and always grows,
--    so new rows are simply added at the end.
ALTER TABLE dbo.SalesRecords
    ADD CONSTRAINT PK_SalesRecords PRIMARY KEY CLUSTERED (RecordId);

-- 2. Non-clustered index on CustomerId.
--    A separate, sorted list of CustomerId values, each pointing to its row (by RecordId).
--    To return other columns, SQL Server must go back to the table for each row: a "Key Lookup".
CREATE NONCLUSTERED INDEX IX_SalesRecords_CustomerId
    ON dbo.SalesRecords (CustomerId);

-- 3. Non-clustered index on OrderDate.
--    INCLUDE (TotalAmount) stores TotalAmount in the index too, so a query that only needs
--    OrderDate and TotalAmount is answered from the index alone, with no Key Lookup.
--    An index that contains every column a query needs is called a "covering" index.
CREATE NONCLUSTERED INDEX IX_SalesRecords_OrderDate
    ON dbo.SalesRecords (OrderDate)
    INCLUDE (TotalAmount);
GO

-- Show the indexes that now exist on the table.
SELECT name AS IndexName, type_desc AS IndexType
FROM sys.indexes
WHERE object_id = OBJECT_ID('dbo.SalesRecords')
ORDER BY index_id;
GO
