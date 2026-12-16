# Day 8 – Piece 2: Covering Indexes + Included Columns

## Objective

Show, with real execution plans and logical-read measurements, how a **covering index** removes a **Key Lookup**:

1. create a table `dbo.SalesRecordsCovering` with 100,000 rows and a clustered primary key on `RecordId`;
2. **before:** with a non-clustered index on `CustomerId` that has **no** `INCLUDE` columns, run a query that filters by `CustomerId` and also returns `OrderDate` and `TotalAmount`. It produces an **Index Seek + Key Lookup**;
3. change the index so it **includes** `OrderDate` and `TotalAmount`;
4. **after:** run exactly the same query again. The Key Lookup is gone;
5. compare the logical reads and the execution plans.

The measured results and what they mean are in [Results.md](Results.md).

Piece 1 (`Day8/piece1`, table `dbo.SalesRecords`) is not touched. Piece 2 uses its own table.

## Files

| File | What it does |
| --- | --- |
| `Schema.sql` | Creates `dbo.SalesRecordsCovering` with the clustered primary key on `RecordId`, and the "before" index `IX_SalesRecordsCovering_CustomerId` on `CustomerId` **without** `INCLUDE` |
| `GenerateData.sql` | Inserts 100,000 rows with `GENERATE_SERIES` (same data on every run), then rebuilds the indexes so they are compact |
| `Queries.sql` | The test query, with `SET STATISTICS IO ON` and the actual execution plan. Run **before** and **after** `Indexes.sql`, without changes |
| `Indexes.sql` | Replaces the index with the covering version: same name, same key, plus `INCLUDE (OrderDate, TotalAmount)`. Shows the index size before and after |
| `Results.md` | The before/after numbers, the execution plans and the explanation |
| `evidences/` | The real output of every step, and the two actual execution plans (`plans/*.sqlplan`) |

## The table

The table has the same columns and the same data formulas as Piece 1, so the two pieces are easy to compare.

| Column | Type | Values |
| --- | --- | --- |
| `RecordId` | INT | 1 to 100,000, clustered primary key |
| `CustomerId` | INT | 5,000 customers, 20 sales each |
| `ProductId` | INT | 200 products |
| `OrderDate` | DATE | 2024-01-01 to 2025-12-30 |
| `Quantity` | INT | 1 to 10 |
| `UnitPrice` | DECIMAL(10,2) | 10.00 to 509.00 |
| `TotalAmount` | DECIMAL(12,2) | `Quantity * UnitPrice` |
| `Region` | VARCHAR(10) | North, South, East, West |

## The index, before and after

| | Definition | Contains |
| --- | --- | --- |
| **Before** (`Schema.sql`) | `CREATE NONCLUSTERED INDEX IX_SalesRecordsCovering_CustomerId ON dbo.SalesRecordsCovering (CustomerId);` | `CustomerId` (key) + `RecordId` (the clustered key, kept automatically as a pointer to the row) |
| **After** (`Indexes.sql`) | `CREATE NONCLUSTERED INDEX IX_SalesRecordsCovering_CustomerId ON dbo.SalesRecordsCovering (CustomerId) INCLUDE (OrderDate, TotalAmount) WITH (DROP_EXISTING = ON);` | the same, **plus** `OrderDate` and `TotalAmount` |

The test query is:

```sql
SELECT RecordId, CustomerId, OrderDate, TotalAmount
FROM dbo.SalesRecordsCovering
WHERE CustomerId = 1234;
```

It needs four columns. The "before" index has only two of them, so SQL Server must fetch `OrderDate` and `TotalAmount` from the table: a Key Lookup. The "after" index has all four: it **covers** the query.

### Keeping the comparison fair

- **Only the INCLUDE columns change.** `DROP_EXISTING = ON` replaces the index in one statement, keeping its name and key.
- **Same data, same query.** The data never changes between the two runs, and `Queries.sql` runs unchanged.
- **Both indexes are freshly built.** `GenerateData.sql` rebuilds the indexes after loading, so the "before" index is as compact as the "after" index, which `Indexes.sql` builds new.
- **No index hints.** SQL Server chooses the plan by itself both times. Both plans show `ForcedIndex="0"`.

## How to run

The scripts run in the SQL Server 2022 Docker container `day8-sqlserver`, in the database `Day8IndexingDb`.

`GenerateData.sql` uses `GENERATE_SERIES`, which needs database compatibility level **160** (`Day8IndexingDb` is at 160).

Run the scripts in this order, from Git Bash at the repository root. `Queries.sql` only reads (it changes no data and no pages), so running it again gives the same numbers as long as the index has not changed.

| Step | Script | Saved as |
| --- | --- | --- |
| 1 | `Schema.sql` | `evidences/01-schema.txt` |
| 2 | `GenerateData.sql` | `evidences/02-generate-data.txt` |
| 3 | `Queries.sql` (before) | `evidences/03-queries-before-covering.txt` and `evidences/plans/before-CustomerId.sqlplan` |
| 4 | `Indexes.sql` | `evidences/04-indexes.txt` |
| 5 | `Queries.sql` (after) | `evidences/05-queries-after-covering.txt` and `evidences/plans/after-CustomerId.sqlplan` |

Each step is the same two commands: copy the script into the container, then run it with `sqlcmd`.

```sh
docker cp Day8/piece2/Schema.sql day8-sqlserver:/tmp/script.sql
docker exec day8-sqlserver sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost,1433 -U sa -C -i /tmp/script.sql'
```

- **Password:** it is never typed or saved. `sqlcmd` reads it from the container's own `MSSQL_SA_PASSWORD` environment variable.
- **Running `Queries.sql`:** add `-y 0` at the end of the `sqlcmd` command.
  - By default `sqlcmd` cuts long values to **256 characters**, and `-y` can raise that to at most **8,000**. Only `-y 0` removes the limit, and the plan XML is longer than 256 characters.
  - Side effect: `-y 0` also hides the column headers. The returned columns are `RecordId`, `CustomerId`, `OrderDate`, `TotalAmount`.
  - The plan comes out as one line starting with `<ShowPlanXML`. That line was saved as the `.sqlplan` file, and the evidence text shows a pointer to it in its place.
- **Easier alternative in SSMS:** run `Queries.sql` with **Include Actual Execution Plan** (Ctrl+M) turned on. The Messages tab shows the logical reads, and the Execution Plan tab shows the plan.
