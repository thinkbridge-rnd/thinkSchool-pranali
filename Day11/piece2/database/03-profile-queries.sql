/*
    Day 11 - Task 1: execution plan and logical reads of the slow endpoint's two queries.

    READ-ONLY. It creates, changes and deletes nothing: no tables, rows, indexes or schema.
    It never clears the plan cache (no DBCC FREEPROCCACHE). Like every query, steps B and C
    add their own plans to the cache; that is normal SQL Server behaviour, nothing is removed.

    How to run (SSMS):
      1. Open this file and choose Day11OptimizationDb in the toolbar's database box.
      2. Press Ctrl+M ("Include Actual Execution Plan"). The button stays highlighted while it is on.
      3. Press F5 to run steps A, B and C. Run it a second time: the first run may read from disk;
         use the second run's CPU and elapsed times. Logical reads are the same in both runs.
      4. Messages tab: "Table 'Quotes'. Scan count ..., logical reads ..." and
         "SQL Server Execution Times: CPU time = ... ms, elapsed time = ... ms" for each query.
      5. Execution plan tab: one plan per statement. Hover over an operator (or select it and press F4)
         to see Actual Number of Rows, Number of Rows Read, Estimated Number of Rows.
         A missing-index suggestion appears as green text above the plan.
      6. Step D is used on its own, before and after one API request (see Step D).

    Every step starts with the same DB_NAME() guard, so each step can also be run alone
    (select its text, then F5).
*/

------------------------------------------------------------------------------------------------
-- Step A: exact size of dbo.Quotes (the number a full scan is compared with)
------------------------------------------------------------------------------------------------
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

-- in_row_data_page_count : leaf data pages of the clustered index = the rows themselves.
--                          A full scan reads (about) these pages.
-- in_row_used_page_count : in-row pages including the upper levels of the B-tree.
-- lob_used_page_count    : pages for values stored outside the row (large nvarchar(max) values).
-- row_overflow_used_page_count : pages for variable-length values pushed out of an over-full row.
SELECT  N'A. Table size'                  AS Step,
        i.name                            AS IndexName,
        i.type_desc                       AS IndexType,
        ps.row_count                      AS [RowCount],
        ps.in_row_data_page_count         AS InRowDataPages,
        ps.in_row_used_page_count         AS InRowUsedPages,
        ps.lob_used_page_count            AS LobUsedPages,
        ps.row_overflow_used_page_count   AS RowOverflowUsedPages,
        ps.used_page_count                AS TotalUsedPages,
        ps.reserved_page_count            AS TotalReservedPages
FROM sys.dm_db_partition_stats AS ps
JOIN sys.indexes AS i
  ON i.object_id = ps.object_id
 AND i.index_id  = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.Quotes');
GO

------------------------------------------------------------------------------------------------
-- Steps B and C: the API's two queries, with logical reads and CPU/elapsed time
--
-- PENDING (Piece 2): the SQL below is still the PIECE 1 (N+1) text, so it measures the BEFORE state.
-- After the Piece 2 API has run once with EF logging on, replace the two sp_executesql statements
-- with the SQL EF Core actually sends for the new single query, keep the /* Day11 SSMS profiling */
-- prefix, and update the Step D patterns (Targets) to match that SQL. Until then, Step D cannot count
-- the new query.
------------------------------------------------------------------------------------------------
-- They run through sp_executesql with the same parameter types EF Core sends (@p int,
-- @author nvarchar(4000)), so SQL Server plans them like the API's queries. Pasting the SQL with
-- DECLAREd variables instead could produce a different plan.
--
-- The only difference from the API's text is the comment /* Day11 SSMS profiling */ at the start.
-- A comment does not change how SQL Server plans or runs the query, but it gives these runs their
-- own plan-cache entry, so Step D can count the API's executions without mixing in these.
-- (SSMS also uses different SET options than the API, e.g. ARITHABORT ON, which would already
-- give it a separate cache entry; the comment makes the separation explicit.)
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

SET STATISTICS IO ON;
SET STATISTICS TIME ON;

-- Step B: Query 1, the 50 distinct authors (runs once per API request).
PRINT N'===== Step B: Query 1 (distinct authors, @p = 50) =====';
EXEC sp_executesql
    N'/* Day11 SSMS profiling */ SELECT TOP(@p) [q0].[Author]
FROM (SELECT DISTINCT [q].[Author] FROM [Quotes] AS [q]) AS [q0]
ORDER BY [q0].[Author]',
    N'@p int',
    @p = 50;

-- Step C: Query 2, the latest 3 quotes of one author (runs once PER AUTHOR in an API request).
PRINT N'===== Step C: Query 2 (latest quotes, @p = 3, @author = Author 001) =====';
EXEC sp_executesql
    N'/* Day11 SSMS profiling */ SELECT TOP(@p) [q].[Id], [q].[Text], [q].[CreatedAt]
FROM [Quotes] AS [q]
WHERE [q].[Author] = @author
ORDER BY [q].[CreatedAt] DESC, [q].[Id] DESC',
    N'@p int, @author nvarchar(4000)',
    @p = 3,
    @author = N'Author 001';

SET STATISTICS TIME OFF;
SET STATISTICS IO OFF;
GO

------------------------------------------------------------------------------------------------
-- Step D: what SQL Server itself counted for the API's queries (plan-cache statistics)
------------------------------------------------------------------------------------------------
-- Procedure:
--   1. Start the API with the http profile (port 5185). Select this Step D block and press F5.
--      Write down ExecutionCount and TotalLogicalReads for both rows ("before").
--   2. Send exactly ONE request:
--        curl.exe -s -o NUL -w "%{http_code}" "http://localhost:5185/api/authors/slow?authorCount=50"
--   3. Select this Step D block again and press F5 ("after").
--   4. Subtract: after - before.
--        Expected execution-count change: Query 1 +1, Query 2 +50.
--        The logical-read change is the measured cost of that one request in SQL Server.
--
-- Notes:
--   - The numbers are cumulative since the plan was cached, so only the difference is meaningful.
--   - A row says "Not in plan cache" instead of showing 0 when SQL Server has no statistics for
--     that query (for example before the first API request, or after the plan was removed).
--   - Only the API's executions are counted: this query itself and the Step B/C runs
--     (marked "Day11 SSMS profiling") are excluded.
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

WITH Targets AS
(
    SELECT QueryNo, QueryName, Pattern
    FROM (VALUES
            (1, N'Query 1: distinct authors (once per request)',          N'SELECT DISTINCT [q].[Author]'),
            (2, N'Query 2: latest quotes of one author (once per author)', N'WHERE [q].[Author] = @author')
         ) AS t (QueryNo, QueryName, Pattern)
),
CachedStatements AS
(
    SELECT  qs.execution_count,
            qs.total_logical_reads,
            qs.last_logical_reads,
            qs.creation_time,
            qs.last_execution_time,
            st.text AS BatchText,
            SUBSTRING(st.text,
                      qs.statement_start_offset / 2 + 1,
                      (CASE qs.statement_end_offset
                           WHEN -1 THEN DATALENGTH(st.text)
                           ELSE qs.statement_end_offset
                       END - qs.statement_start_offset) / 2 + 1) AS StatementText
    FROM sys.dm_exec_query_stats AS qs
    CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) AS st
    CROSS APPLY (SELECT CONVERT(int, pa.value) AS DatabaseId
                 FROM sys.dm_exec_plan_attributes(qs.plan_handle) AS pa
                 WHERE pa.attribute = N'dbid') AS planDb
    WHERE planDb.DatabaseId = DB_ID()      -- only plans compiled in Day11OptimizationDb
),
Found AS
(
    SELECT  t.QueryNo,
            COUNT(*)                    AS CacheEntries,
            SUM(c.execution_count)      AS ExecutionCount,
            SUM(c.total_logical_reads)  AS TotalLogicalReads,
            MAX(c.last_logical_reads)   AS LastExecutionLogicalReads,
            MIN(c.creation_time)        AS CachedSince,
            MAX(c.last_execution_time)  AS LastExecution
    FROM CachedStatements AS c
    JOIN Targets AS t
      ON CHARINDEX(t.Pattern, c.StatementText) > 0            -- CHARINDEX: [ ] are not wildcards here
    -- Checked on the whole batch text, because a leading comment is not always part of the statement text.
    WHERE CHARINDEX(N'dm_exec_query_stats', c.BatchText) = 0   -- not this Step D query
      AND CHARINDEX(N'Day11 SSMS profiling', c.BatchText) = 0  -- not the Step B/C runs
    GROUP BY t.QueryNo
)
SELECT  N'D. Plan-cache statistics'  AS Step,
        t.QueryNo,
        t.QueryName,
        CASE WHEN f.QueryNo IS NULL
             THEN N'Not in plan cache: no API execution recorded. Send one API request, then run Step D again.'
             ELSE N'Found'
        END                          AS Status,
        f.ExecutionCount,
        f.TotalLogicalReads,
        f.LastExecutionLogicalReads,
        f.CacheEntries,
        f.CachedSince,
        f.LastExecution
FROM Targets AS t
LEFT JOIN Found AS f
  ON f.QueryNo = t.QueryNo
ORDER BY t.QueryNo;
GO
