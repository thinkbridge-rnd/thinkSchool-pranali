# Day 8 – Piece 1: Clustered vs. Non-Clustered Indexes

## Objective

Show, with real measurements, how indexes change the work SQL Server does:

1. create a table `dbo.SalesRecords` with 100,000 rows;
2. create **one clustered index** (on `RecordId`) and **two non-clustered indexes** (on `CustomerId` and `OrderDate`);
3. run simple `SELECT` queries that use each index, with `SET STATISTICS IO ON`;
4. record the **logical reads before and after** creating the indexes, and capture the **actual execution plans**;
5. compare the cost of an `INSERT` without and with the indexes (write-side index maintenance).

The measured results and what they mean are in [Results.md](Results.md).

## Files

| File | What it does |
| --- | --- |
| `Schema.sql` | Creates `dbo.SalesRecords` **without any index** (a heap) |
| `GenerateData.sql` | Inserts 100,000 rows with `GENERATE_SERIES` (same data on every run) |
| `Queries.sql` | The test queries: 3 `SELECT`s (one per index) and a 10,000-row `INSERT` that is rolled back. Run **before** and **after** `Indexes.sql`, without changes |
| `Indexes.sql` | Creates the clustered index and the two non-clustered indexes |
| `Results.md` | The before/after numbers, the execution plans and the findings |
| `evidences/` | The real output of every step, and the actual execution plans (`plans/*.sqlplan`) |

## The table

| Column | Type | Values |
| --- | --- | --- |
| `RecordId` | INT | 1 to 100,000, unique |
| `CustomerId` | INT | 5,000 customers, 20 sales each |
| `ProductId` | INT | 200 products |
| `OrderDate` | DATE | 730 days, 2024-01-01 to 2025-12-30 (136 or 137 sales per day) |
| `Quantity` | INT | 1 to 10 |
| `UnitPrice` | DECIMAL(10,2) | 10.00 to 509.00 |
| `TotalAmount` | DECIMAL(12,2) | `Quantity * UnitPrice` |
| `Region` | VARCHAR(10) | North, South, East, West |

## The indexes

| Index | Type | Why |
| --- | --- | --- |
| `PK_SalesRecords` on `RecordId` | Clustered | Decides the order in which the rows themselves are stored, so a table can have only one. `RecordId` is small, unique, never changes and always increases: an ideal clustered key. |
| `IX_SalesRecords_CustomerId` on `CustomerId` | Non-clustered | Finds all sales of one customer quickly. It stores only `CustomerId` (plus `RecordId` as a pointer to the row), so other columns are fetched from the table with a **Key Lookup**. |
| `IX_SalesRecords_OrderDate` on `OrderDate`, `INCLUDE (TotalAmount)` | Non-clustered, **covering** | Finds all sales of one day. Because it also stores `TotalAmount`, the date query is answered from the index alone, with no Key Lookup. |

## How to run

The scripts run in the SQL Server 2022 Docker container `day8-sqlserver`, in the database `Day8IndexingDb`.

`GenerateData.sql` uses `GENERATE_SERIES`, which needs database compatibility level **160** (`Day8IndexingDb` is at 160).

Run the scripts in this order, from Git Bash at the repository root. To reproduce the before/after comparison, always start again from step 1. If you run only `Queries.sql` again on a table that was already used, the logical reads can differ: the rolled-back test insert leaves page splits in the indexes (see the notes in [Results.md](Results.md)).

| Step | Script | Saved as |
| --- | --- | --- |
| 1 | `Schema.sql` | `evidences/01-schema.txt` |
| 2 | `GenerateData.sql` | `evidences/02-generate-data.txt` |
| 3 | `Queries.sql` (before indexes) | `evidences/03-queries-before-indexes.txt` |
| 4 | `Indexes.sql` | `evidences/04-indexes.txt` |
| 5 | `Queries.sql` (after indexes) | `evidences/05-queries-after-indexes.txt` |

Each step is the same two commands: copy the script into the container, then run it with `sqlcmd`.

```sh
docker cp Day8/piece1/Schema.sql day8-sqlserver:/tmp/script.sql
docker exec day8-sqlserver sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost,1433 -U sa -C -i /tmp/script.sql'
```

- **Password:** it is never typed or saved. `sqlcmd` reads it from the container's own `MSSQL_SA_PASSWORD` environment variable.
- **Running `Queries.sql`:** add `-y 0` at the end of the `sqlcmd` command. By default `sqlcmd` cuts long values to **256 characters**. `-y` can raise that limit to at most **8,000** (`-y 8000`), and only `-y 0` removes it completely. Some execution plans are longer than 8,000 characters (the plan of the test `INSERT` is about 17,400), so `Queries.sql` needs `-y 0`.
  - Side effect: `-y 0` also hides the column headers in that output.
  - Each plan comes out as one line starting with `<ShowPlanXML`. That line was saved as a `.sqlplan` file in `evidences/plans/`, which SSMS or Azure Data Studio open as a graphical plan.
- **Easier alternative in SSMS:** run `Queries.sql` with **Include Actual Execution Plan** (Ctrl+M) turned on. The Messages tab then shows the logical reads, and the Execution Plan tab shows the plans.
