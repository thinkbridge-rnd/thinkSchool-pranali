# Day 8 – Piece 2: Results

All numbers below were copied from the files in `evidences/` and from the two actual execution plans in `evidences/plans/`. Nothing is estimated.

- **Server:** SQL Server 2022 (16.0.4335.5), Docker container `day8-sqlserver`, database `Day8IndexingDb`.
- **Data:** `dbo.SalesRecordsCovering`, 100,000 rows, 5,000 customers, dates from 2024-01-01 to 2025-12-30 (`evidences/02-generate-data.txt`).

**What a "logical read" is:** SQL Server stores data in 8 KB pages, and a logical read is one page read from memory. `SET STATISTICS IO ON` prints this count for every query.

The test query, identical in both runs:

```sql
SELECT RecordId, CustomerId, OrderDate, TotalAmount
FROM dbo.SalesRecordsCovering
WHERE CustomerId = 1234;
```

## 1. Before vs. after

| | **Before**: index on `CustomerId`, no INCLUDE | **After**: same index + `INCLUDE (OrderDate, TotalAmount)` |
| --- | --- | --- |
| Rows returned | 20 | 20 (the same 20 rows, with the same values) |
| **Logical reads** (`STATISTICS IO`) | **62** | **2** |
| Plan operators | Nested Loops → **Index Seek** + **Key Lookup** | **Index Seek** only |
| Index used | `IX_SalesRecordsCovering_CustomerId`, then `PK_SalesRecordsCovering` for the lookups | `IX_SalesRecordsCovering_CustomerId` only |
| Key Lookup | yes: 20 executions, 60 logical reads | **none** |
| Estimated plan cost (optimizer's own estimate) | 0.0651 | 0.0033 |
| Index size (`used_page_count`) | 176 pages | 340 pages |

**Difference in logical reads:** 62 − 2 = **60 fewer reads**, which is **31× fewer**. The 60 reads saved are exactly the 60 reads the Key Lookups cost.

Sources:
- `evidences/03-queries-before-covering.txt` line 22 (62 reads)
- `evidences/05-queries-after-covering.txt` line 22 (2 reads)
- the rows returned are lines 2–21 of both files, and they are identical
- `evidences/04-indexes.txt` (176 → 340 pages, and the new index definition)
- the plans: `evidences/plans/before-CustomerId.sqlplan` and `evidences/plans/after-CustomerId.sqlplan`

## 2. The execution plans

Open the `.sqlplan` files in SSMS or Azure Data Studio to see them graphically. The figures below come from the plans' runtime information.

### Before: `before-CustomerId.sqlplan`

```text
Nested Loops                                    20 rows
├─ Index Seek     IX_SalesRecordsCovering_CustomerId    20 rows read, 2 logical reads, 1 execution
└─ Key Lookup     PK_SalesRecordsCovering               20 rows, 60 logical reads, 20 executions
```

1. The **Index Seek** finds the 20 index entries for `CustomerId = 1234` in 2 reads. Each entry holds `CustomerId` and `RecordId`.
2. The query also needs `OrderDate` and `TotalAmount`, which are not in the index. So for **each** of the 20 rows, SQL Server takes its `RecordId` and looks the row up in the clustered index: that is the **Key Lookup**.
   - In the XML it appears as a Clustered Index Seek with `Lookup="1"`.
   - It ran **20 times** and read 60 pages, which is 3 per lookup.
3. **Nested Loops** joins each index entry with its looked-up row.

### After: `after-CustomerId.sqlplan`

```text
Index Seek     IX_SalesRecordsCovering_CustomerId      20 rows read, 2 logical reads, 1 execution
```

- There is only **one operator**: the Index Seek on the same index.
- There is no Key Lookup (no `Lookup="1"` anywhere in the plan) and no Nested Loops.
- The `PK_SalesRecordsCovering` clustered index is not touched at all.

Neither plan uses an index hint: both show `ForcedIndex="0"` and `ForceSeek="0"`. SQL Server chose both plans by itself.

## 3. Why the INCLUDE columns eliminated the Key Lookup

A non-clustered index is a separate, sorted copy of some of the table's columns.

- **Before**, `IX_SalesRecordsCovering_CustomerId` stored only:
  - `CustomerId`, the index key;
  - `RecordId`, the clustered key, which every non-clustered index stores as its pointer back to the table row.

  The query asks for `OrderDate` and `TotalAmount` too. SQL Server could *find* the 20 rows in the index, but had to go back to the table **once per row** to read the two missing columns.
- **After**, `INCLUDE (OrderDate, TotalAmount)` stores those two columns in the index as well. Now the index holds **all four columns the query needs**: `CustomerId`, `RecordId`, `OrderDate` and `TotalAmount`. It **covers** the query, so SQL Server reads everything from the index and never goes back to the table.
- **Why `INCLUDE` and not more key columns?** Included columns are stored only at the bottom (leaf) level of the index and are not part of the sort order. The index is still searched by `CustomerId` alone, exactly as before. The included columns are simply carried along.

## 4. The cost of covering

Covering is not free:

- **The index almost doubled in size**, from 176 to 340 pages (`evidences/04-indexes.txt`), because every index entry now also stores `OrderDate` and `TotalAmount`.
- **Writes cost more.** Every insert, and every update of `OrderDate` or `TotalAmount`, must now also maintain those columns in this index. Piece 1 measured this kind of write cost; it was not re-measured here.

The Key Lookup saving is per row: here it was 3 reads for each of the 20 rows. So a covering index pays off most for queries that run often and return several rows. It is worth adding only the columns that frequent queries really need.

## 5. Conclusion

| | Before | After |
| --- | ---: | ---: |
| Logical reads | 62 | **2** |
| Key Lookups | 20 | **0** |
| Plan | Index Seek + Key Lookup + Nested Loops | **Index Seek only** |
| Index size | 176 pages | 340 pages |

1. A non-clustered index that does not contain every column a query needs forces a **Key Lookup** for every matching row.
2. Adding the missing columns with **`INCLUDE`** makes the index **covering**. The Key Lookup disappears, and the logical reads drop from 62 to 2.
3. The price is a bigger index and more work on writes, so include only the columns your important queries need.

## Notes

- The query ran once in each state. Logical reads don't depend on timing, and `Queries.sql` changes no data, so a single run is enough to compare them.
- All reads were from memory: physical reads were 0 in both runs.
- **Parameterization:** SQL Server parameterized the query automatically: the plan's statement text shows `[CustomerId]=@1`. The plan is still the real plan for `CustomerId = 1234`; the plan was simply stored in a reusable form. Changing the index with `DROP_EXISTING` makes SQL Server compile a new plan, which is why the "after" plan differs.
