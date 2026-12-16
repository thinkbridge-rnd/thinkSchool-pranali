# Day 8 – Piece 1: Results

All numbers below were copied from the files in `evidences/`. Nothing is estimated.

- **Server:** SQL Server 2022 (16.0.4335.5), Docker container `day8-sqlserver`, database `Day8IndexingDb`.
- **Data:** `dbo.SalesRecords`, 100,000 rows, 5,000 customers, dates from 2024-01-01 to 2025-12-30 (`evidences/02-generate-data.txt`).

**What a "logical read" is:** SQL Server stores data in 8 KB pages, and a logical read is one page read from memory. `SET STATISTICS IO ON` prints this count for every query. It is the standard way to measure how much work a query does, because it does not depend on how fast the machine is.

## 1. Reads: before vs. after the indexes

`Queries.sql` ran twice without any change: before `Indexes.sql` and after it.

| Query | Index it demonstrates | Rows returned | Logical reads **before** | Logical reads **after** | Improvement |
| --- | --- | ---: | ---: | ---: | --- |
| 1. `WHERE RecordId = 50000` | clustered `PK_SalesRecords` | 1 | 676 | **3** | 225× fewer |
| 2. `WHERE CustomerId = 1234` | non-clustered `IX_SalesRecords_CustomerId` | 20 | 676 | **62** | 11× fewer |
| 3. `WHERE OrderDate = '2024-06-01'` | non-clustered `IX_SalesRecords_OrderDate` | 137 | 676 | **3** | 225× fewer |

Sources:
- `evidences/03-queries-before-indexes.txt` (lines 3, 25, 164)
- `evidences/05-queries-after-indexes.txt` (lines 3, 25, 164)

## 2. Actual execution plans

The plans are in `evidences/plans/` and open graphically in SSMS or Azure Data Studio. "Rows read" and the per-operator reads come from the plan's runtime information.

| Query | Before indexes | After indexes |
| --- | --- | --- |
| 1 | `before-1-RecordId.sqlplan`: **Table Scan**. Read all 100,000 rows (676 pages) to return 1 | `after-1-RecordId.sqlplan`: **Clustered Index Seek** on `PK_SalesRecords`. Read 1 row, 3 pages |
| 2 | `before-2-CustomerId.sqlplan`: **Table Scan**. Read 100,000 rows to return 20 | `after-2-CustomerId.sqlplan`: **Index Seek** on `IX_SalesRecords_CustomerId` (20 rows, 2 pages), then **Key Lookup** on `PK_SalesRecords` (20 lookups, 60 pages), joined by **Nested Loops** |
| 3 | `before-3-OrderDate.sqlplan`: **Table Scan**. Read 100,000 rows to return 137 | `after-3-OrderDate.sqlplan`: **Index Seek** on `IX_SalesRecords_OrderDate`. Read 137 rows, 3 pages, **no Key Lookup** |

### What this shows

- **Without indexes, every query reads the whole table.** All three queries cost the same 676 pages, whether they return 1 row or 137. SQL Server has no way to find the rows except by checking every one (Table Scan).
- **The clustered index (query 1)** keeps the rows sorted by `RecordId` in a tree. Instead of reading every page, SQL Server follows the tree down to the page that holds the row. The plan shows a Clustered Index Seek that read **1 row** and **3 pages**.
- **The non-clustered index on `CustomerId` (query 2)** finds the 20 matching `RecordId`s in **2 reads** (Index Seek, 20 rows read). But the query also asks for `OrderDate` and `TotalAmount`, which this index does not contain. So for each of the 20 rows SQL Server does a **Key Lookup**: it goes back to the clustered index to fetch the missing columns.
  - The plan shows the Key Lookup executed 20 times and read 60 pages in total, which is 3 per lookup.
  - Total: 2 + 60 = **62 reads**. Most of the cost is the lookups.
  - It is still 11× cheaper than scanning, but the cost grows with every extra row returned.
- **The non-clustered index on `OrderDate` (query 3)** includes `TotalAmount`, so it contains every column the query needs. This is a **covering index**: no Key Lookup, only **3 reads** for 137 rows.
  - The plan shows one Index Seek that read exactly the 137 matching index rows (rows read = rows returned = 137).
  - The evidence does not show how those 3 pages divide between the upper levels of the index and its leaf pages, so this document makes no claim about that.

## 3. Writes: the cost of maintaining indexes

Indexes are not free. Every row inserted into the table must also be inserted into every index.

**How it was measured:**
- `Queries.sql` inserts 10,000 rows inside a transaction.
- While still in the transaction, it reads how much transaction log the insert wrote.
- It then **rolls back**, so the table keeps its 100,000 rows. `RowsAfterRollback` = 100000 in both runs.
- The new rows were prepared in a temporary table `#NewRows` first, so preparing them is not part of the measured insert.

| `INSERT` of 10,000 rows | Before (no index, heap) | After (clustered + 2 non-clustered) |
| --- | ---: | ---: |
| Logical reads on `SalesRecords` | 10,068 | **57,639** |
| Logical reads on `Worktable` (temporary work area) | – | **20,319** |
| Transaction log written | 1,469,528 bytes (1.4 MB) | **5,993,828 bytes (5.7 MB)** |
| Operators in the actual plan | `Table Insert` | `Clustered Index Insert` + `Index Insert` (CustomerId) + `Index Insert` (OrderDate), with `Table Spool` and `Sort` |

Sources:
- `evidences/03-queries-before-indexes.txt` (lines 167, 170)
- `evidences/05-queries-after-indexes.txt` (lines 167, 168, 171)
- Plans: `before-4-Insert.sqlplan`, `after-4-Insert.sqlplan`

Line 166 of each file is the `SELECT … INTO #NewRows` that prepares the rows. It is not part of the insert.

### What this shows

- With three indexes, the same insert wrote **about 4 times more transaction log** and did **about 5.7 times more logical reads** (plus 20,319 Worktable reads).
- The plan shows why: each row is written **three times**, once into the clustered index and once into each non-clustered index. The actual plan (`after-4-Insert.sqlplan`) does this in order:
  1. **Sort**: sorts the 10,000 new rows by `RecordId`.
  2. **Clustered Index Insert**: inserts them into `PK_SalesRecords`.
  3. **Eager Spool** (a `Table Spool` operator): saves the inserted rows in a temporary work table (the Worktable reads).
  4. **Two Index Inserts**: each one reads the rows back from the spool and inserts them into its index, one for `IX_SalesRecords_CustomerId` and one for `IX_SalesRecords_OrderDate`.
- The comparison is "no index at all" against "three indexes", so it shows the total cost of all three together.

## 4. Conclusion

| | Without indexes | With indexes |
| --- | --- | --- |
| Finding 1 row by `RecordId` | reads the whole table (676 pages) | 3 pages |
| Finding 20 rows by `CustomerId` | 676 pages | 62 pages (mostly Key Lookups) |
| Finding 137 rows by `OrderDate` | 676 pages | 3 pages (covering index) |
| Inserting 10,000 rows | 1.4 MB of log | 5.7 MB of log |

1. **Indexes make searches much cheaper**: 11× to 225× fewer pages read in these tests.
2. **The clustered index is the table itself, kept in order.** Choose a small, unique, ever-increasing key like `RecordId`.
3. **A non-clustered index that does not contain all the needed columns causes a Key Lookup for every row.** Adding the missing columns with `INCLUDE` makes the index *covering* and removes the lookups.
4. **Every index makes writes more expensive.** Only create the indexes your queries really need.

## Notes

- Each query ran once per stage. Logical reads don't depend on timing, so a single run is enough to compare them.
- All reads were from memory: physical reads were 0 in every query.
- **Reproducing the comparison:** the data is generated from fixed formulas (no random values). The before/after comparison can be reproduced by starting again from `Schema.sql` and running the scripts in order: `Schema.sql` → `GenerateData.sql` → `Queries.sql` → `Indexes.sql` → `Queries.sql`.
- **Running only `Queries.sql` again** against a table that has already been used may give different logical-read counts. The 10,000-row test insert splits index pages to make room for the new rows. `ROLLBACK` removes the rows, but it does not undo those page splits, so the indexes keep more pages than before.
