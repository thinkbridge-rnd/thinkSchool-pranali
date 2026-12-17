-- Day 8, Piece 2 - Step 1: create the table and its starting ("before") indexes.
--
-- 1. A clustered primary key on RecordId: the table rows themselves are stored sorted by RecordId.
-- 2. A non-clustered index on CustomerId WITHOUT any INCLUDE columns. It stores only CustomerId
--    (plus RecordId, which every non-clustered index keeps as a pointer to the table row).
--    A query that filters on CustomerId but also needs OrderDate and TotalAmount must therefore
--    go back to the table for every matching row: a "Key Lookup". That is the "before" situation.

USE Day8IndexingDb;
GO

DROP TABLE IF EXISTS dbo.SalesRecordsCovering;
GO

CREATE TABLE dbo.SalesRecordsCovering (
    RecordId    INT           NOT NULL,
    CustomerId  INT           NOT NULL,
    ProductId   INT           NOT NULL,
    OrderDate   DATE          NOT NULL,
    Quantity    INT           NOT NULL,
    UnitPrice   DECIMAL(10,2) NOT NULL,
    TotalAmount DECIMAL(12,2) NOT NULL,   -- Quantity * UnitPrice
    Region      VARCHAR(10)   NOT NULL,
    CONSTRAINT PK_SalesRecordsCovering PRIMARY KEY CLUSTERED (RecordId)
);
GO

-- The "before" index: key column CustomerId only, no INCLUDE.
CREATE NONCLUSTERED INDEX IX_SalesRecordsCovering_CustomerId
    ON dbo.SalesRecordsCovering (CustomerId);
GO
