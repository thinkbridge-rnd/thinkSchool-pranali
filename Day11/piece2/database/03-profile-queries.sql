/*
    Day 11 - Piece 2: execution plan and logical reads of the queries behind the slow endpoint.

    READ-ONLY. It creates, changes and deletes nothing: no tables, rows, indexes or schema.
    It never clears the plan cache (no DBCC FREEPROCCACHE). Like every query, steps B, C and D
    add or read plan-cache entries; that is normal SQL Server behaviour, nothing is removed.

    What each step covers:
      Step A  exact size of dbo.Quotes (the number a full scan is compared with).
      Step B  PIECE 1 (N+1) queries: the BEFORE version. They are kept only for comparison.
              The Piece 2 API no longer sends them. Their measured numbers are in Piece 1's EXERCISE.md.
      Step C  PIECE 2 FINAL query: ONE statement with OUTER APPLY, @p0 = 50 (authors), @p1 = 3 (quotes per author).
              This is the query the Piece 2 endpoint sends. Its measured numbers are in Piece 2's EXERCISE.md, section 7.
      Step D  plan-cache counts for the PIECE 2 FINAL query, for the requests sent by the API.

    Not in this file: the Piece 2 INTERMEDIATE LINQ version (LEFT JOIN + ROW_NUMBER). Its SQL was generated
    by EF Core and is not stored in the repo, so it cannot be replayed here. Its measured numbers are only
    in EXERCISE.md (sections 3, 7 and 8).

    How to run (SSMS):
      1. Open this file and choose Day11OptimizationDb in the toolbar's database box.
      2. Press Ctrl+M ("Include Actual Execution Plan"). The button stays highlighted while it is on.
      3. Select Steps A, B and C and press F5. Run them a second time: the first run may read from disk,
         so use the second run's CPU and elapsed times. Logical reads are the same in both runs.
      4. Messages tab, for each query: "Table 'Quotes'. Scan count ..., logical reads ..." and
         "SQL Server Execution Times: CPU time = ... ms, elapsed time = ... ms".
      5. Execution plan tab: one plan per statement. Hover over an operator (or select it and press F4)
         to see Actual Number of Rows, Number of Rows Read and Estimated Number of Rows.
         A missing-index suggestion appears as green text above the plan.
      6. Step D is run on its own, before and after one API request (see Step D).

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
-- Non-clustered indexes (IX_Quotes_Author_CreatedAt_Id in Piece 2) appear as extra rows.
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
-- Steps B and C: logical reads, CPU and elapsed time, and the plan of each query
--
-- Both use sp_executesql with the same parameter types EF Core sends (int, and nvarchar for the
-- author), so SQL Server plans them like the API's queries. Pasting the SQL with DECLAREd variables
-- instead could produce a different plan.
--
-- The only difference from the API's text is the comment /* Day11 SSMS profiling */ at the start.
-- A comment does not change how SQL Server plans or runs the query, but it gives these runs their
-- own plan-cache entry, so Step D does not count them. (SSMS also uses different SET options than
-- the API, e.g. ARITHABORT ON, which already gives it a separate cache entry.)
------------------------------------------------------------------------------------------------
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

SET STATISTICS IO ON;
SET STATISTICS TIME ON;

-- Step B: PIECE 1 (N+1) queries, the BEFORE version. Not sent by the Piece 2 API any more.
-- Query 1 runs once per request; Query 2 ran once PER AUTHOR (50 times per request).
PRINT N'===== Step B1: PIECE 1 (N+1) Query 1, distinct authors, @p = 50 =====';
EXEC sp_executesql
    N'/* Day11 SSMS profiling */ SELECT TOP(@p) [q0].[Author]
FROM (SELECT DISTINCT [q].[Author] FROM [Quotes] AS [q]) AS [q0]
ORDER BY [q0].[Author]',
    N'@p int',
    @p = 50;

PRINT N'===== Step B2: PIECE 1 (N+1) Query 2, latest quotes of one author, @p = 3, @author = Author 001 =====';
EXEC sp_executesql
    N'/* Day11 SSMS profiling */ SELECT TOP(@p) [q].[Id], [q].[Text], [q].[CreatedAt]
FROM [Quotes] AS [q]
WHERE [q].[Author] = @author
ORDER BY [q].[CreatedAt] DESC, [q].[Id] DESC',
    N'@p int, @author nvarchar(4000)',
    @p = 3,
    @author = N'Author 001';

-- Step C: PIECE 2 FINAL query, one statement for the whole request (the query the endpoint sends).
-- @p0 = authorCount = 50 (distinct authors), @p1 = QuotesPerAuthor = 3 (latest quotes per author).
-- Look for: an Index Seek on IX_Quotes_Author_CreatedAt_Id inside the OUTER APPLY, and 150 result rows.
-- If the plan shows something else, record what you see; do not assume the expected shape.
PRINT N'===== Step C: PIECE 2 FINAL query (OUTER APPLY), @p0 = 50, @p1 = 3 =====';
EXEC sp_executesql
    N'/* Day11 SSMS profiling */ SELECT a.[Author] AS [Author], q.[Id] AS [Id], q.[Text] AS [Text], q.[CreatedAt] AS [CreatedAt]
FROM (SELECT DISTINCT TOP (@p0) [Author] FROM [Quotes] ORDER BY [Author]) AS a
OUTER APPLY (
    SELECT TOP (@p1) [Id], [Text], [CreatedAt]
    FROM [Quotes]
    WHERE [Author] = a.[Author]
    ORDER BY [CreatedAt] DESC, [Id] DESC
) AS q
ORDER BY a.[Author], q.[CreatedAt] DESC, q.[Id] DESC',
    N'@p0 int, @p1 int',
    @p0 = 50,
    @p1 = 3;

SET STATISTICS TIME OFF;
SET STATISTICS IO OFF;
GO

------------------------------------------------------------------------------------------------
-- Step D: what SQL Server itself counted for the Piece 2 FINAL query sent by the API
------------------------------------------------------------------------------------------------
-- Procedure:
--   1. Start the API with the http profile (port 5185). Select this Step D block and press F5.
--      Write down ExecutionCount and TotalLogicalReads ("before").
--   2. Send exactly ONE request:
--        curl.exe -s -o NUL -w "%{http_code}" "http://localhost:5185/api/authors/slow?authorCount=50"
--   3. Select this Step D block again and press F5 ("after").
--   4. Subtract: after - before.
--        Expected execution-count change: +1 (the endpoint sends one statement per request).
--        The logical-read change is the cost of that one request in SQL Server.
--
-- Notes:
--   - The numbers are cumulative since the plan was cached, so only the difference is meaningful.
--   - "Not in plan cache" means SQL Server has no statistics for the query yet (for example before
--     the first API request, or after the plan was removed). It is not a zero.
--   - Matching is based on two distinctive SQL fragments from the Piece 2 final query, which must both
--     appear in the same cached statement. The fragments come from reading the endpoint's source.
--     The first real API execution must be verified: after one request, the row must show "Found".
--     If it shows "Not in plan cache", the fragments do not match the cached text and must be corrected.
--   - Step B/C runs (marked "Day11 SSMS profiling") and this query itself are excluded.
--   - Piece 1 patterns are not counted here: the Piece 2 API no longer sends those queries.
IF DB_NAME() <> N'Day11OptimizationDb'
BEGIN
    THROW 50001, N'Refusing to run: the current database is not Day11OptimizationDb. Select it in the SSMS database box.', 1;
END;

WITH Targets AS
(
    SELECT QueryNo, QueryName
    FROM (VALUES
            (1, N'Piece 2 final query: OUTER APPLY (once per API request)')
         ) AS t (QueryNo, QueryName)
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
    -- Matching is based on distinctive SQL fragments, and BOTH must be in the same cached statement.
    -- The first real API execution must be verified (see the notes above).
    -- CHARINDEX: [ ] are not wildcards here. Targets has one row; it only supplies the query number.
    FROM CachedStatements AS c
    CROSS JOIN Targets AS t
    WHERE CHARINDEX(N'FROM (SELECT DISTINCT TOP (@p0) [Author] FROM [Quotes] ORDER BY [Author]) AS a', c.StatementText) > 0
      AND CHARINDEX(N'SELECT TOP (@p1) [Id], [Text], [CreatedAt]', c.StatementText) > 0
      -- Exclusions are checked on the whole batch text, because a leading comment is not always part of the statement text.
      AND CHARINDEX(N'dm_exec_query_stats', c.BatchText) = 0   -- not this Step D query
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
