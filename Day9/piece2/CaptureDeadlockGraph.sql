-- Read the most recent deadlock graph recorded by the built-in
-- system_health Extended Events session (no server changes needed).
-- The XML is written on one line; it is saved as evidences/deadlock.xdl (see EXERCISE.md).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;   -- required by XML methods such as .query(); sqlcmd defaults to OFF

SELECT TOP (1)
    CAST(event_data AS XML).query('(event/data[@name="xml_report"]/value/deadlock)[1]')
FROM sys.fn_xe_file_target_read_file(N'system_health*.xel', NULL, NULL, NULL)
WHERE object_name = N'xml_deadlock_report'
ORDER BY timestamp_utc DESC;
GO
