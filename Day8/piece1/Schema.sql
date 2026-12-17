-- Day 8, Piece 1 - Step 1: create the table.
--
-- The table is created WITHOUT any index or primary key. A table like this is called a "heap":
-- its rows are stored in no particular order. This lets us measure the queries first without
-- any index (the "before" numbers), and then again after Indexes.sql has added the indexes.

USE Day8IndexingDb;
GO

DROP TABLE IF EXISTS dbo.SalesRecords;
GO

CREATE TABLE dbo.SalesRecords (
    RecordId    INT           NOT NULL,   -- unique number of the sale (clustered index key later)
    CustomerId  INT           NOT NULL,   -- who bought            (non-clustered index later)
    ProductId   INT           NOT NULL,   -- what was bought
    OrderDate   DATE          NOT NULL,   -- when it was bought    (non-clustered index later)
    Quantity    INT           NOT NULL,
    UnitPrice   DECIMAL(10,2) NOT NULL,
    TotalAmount DECIMAL(12,2) NOT NULL,   -- Quantity * UnitPrice
    Region      VARCHAR(10)   NOT NULL
);
GO
