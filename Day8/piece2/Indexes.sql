-- Day 8, Piece 2 - Step 4: turn the CustomerId index into a COVERING index.
-- Run this AFTER the first ("before") run of Queries.sql.
--
-- INCLUDE (OrderDate, TotalAmount) stores those two columns in the leaf level of the index.
-- They are not part of the index key (the index is still sorted and searched by CustomerId only);
-- they are just carried along, so a query that needs them can read them from the index itself.
--
-- DROP_EXISTING = ON replaces the existing index of the same name in one statement, so the
-- index keeps its name and only its definition changes. The query in Queries.sql needs
-- RecordId, CustomerId, OrderDate and TotalAmount. After this change the index contains all four:
--   CustomerId                -> index key
--   RecordId                  -> clustered key, stored in every non-clustered index automatically
--   OrderDate, TotalAmount    -> INCLUDE columns
-- An index that contains every column a query needs is called a "covering" index.

USE Day8IndexingDb;
GO

SET NOCOUNT ON;
GO

-- Size of the index BEFORE the change.
SELECT 'before' AS Moment, i.name AS IndexName, ps.used_page_count AS UsedPages
FROM sys.indexes AS i
JOIN sys.dm_db_partition_stats AS ps ON ps.object_id = i.object_id AND ps.index_id = i.index_id
WHERE i.object_id = OBJECT_ID('dbo.SalesRecordsCovering') AND i.name = 'IX_SalesRecordsCovering_CustomerId';
GO

CREATE NONCLUSTERED INDEX IX_SalesRecordsCovering_CustomerId
    ON dbo.SalesRecordsCovering (CustomerId)
    INCLUDE (OrderDate, TotalAmount)
    WITH (DROP_EXISTING = ON);
GO

-- Size of the index AFTER the change: the included columns make it bigger.
SELECT 'after' AS Moment, i.name AS IndexName, ps.used_page_count AS UsedPages
FROM sys.indexes AS i
JOIN sys.dm_db_partition_stats AS ps ON ps.object_id = i.object_id AND ps.index_id = i.index_id
WHERE i.object_id = OBJECT_ID('dbo.SalesRecordsCovering') AND i.name = 'IX_SalesRecordsCovering_CustomerId';

-- The definition of the index now: key column and included columns.
SELECT i.name AS IndexName, c.name AS ColumnName,
       CASE WHEN ic.is_included_column = 1 THEN 'INCLUDE' ELSE 'KEY' END AS ColumnRole
FROM sys.indexes AS i
JOIN sys.index_columns AS ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE i.object_id = OBJECT_ID('dbo.SalesRecordsCovering') AND i.name = 'IX_SalesRecordsCovering_CustomerId'
ORDER BY ic.is_included_column, ic.index_column_id;
GO
