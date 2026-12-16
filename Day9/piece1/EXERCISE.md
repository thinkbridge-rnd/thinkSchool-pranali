# Day 9 – Piece 1: Isolation Levels and Read Anomalies

## Objective

Use two sessions to reproduce the three read anomalies, and show which isolation level prevents each one:

1. **Dirty read:** a session reads a change that is not committed yet and is later rolled back.
2. **Non-repeatable read:** a session reads the same row twice and gets two different values.
3. **Phantom read:** a session counts the rows in a range twice and gets two different counts, because a new row was inserted.

Each anomaly is tested at all four lock-based isolation levels, from READ UNCOMMITTED to SERIALIZABLE.

The results are in [Results.md](Results.md).

## Setup

- **Server:** SQL Server 2022, Docker container `day8-sqlserver`. This is the Day 8 container, reused here; nothing in Day 8 was changed.
- **Database:** `Day9ConcurrencyDb`.
- **`READ_COMMITTED_SNAPSHOT`:** OFF (`evidences/00-database-settings.txt`). This matters: with it ON, READ COMMITTED would read old row versions instead of waiting for locks, and the demos would behave differently.
- **Table:** `dbo.Accounts`, created by `Setup.sql`, with three rows:

| AccountId | AccountName | Balance |
| --- | --- | --- |
| 1 | Alice | 1000.00 |
| 2 | Bob | 1500.00 |
| 3 | Charlie | 2000.00 |

**Run `Setup.sql` before every test.** It drops the table and creates it again, so every test starts from the same data. Without this, an earlier test can leave a different value behind, such as Alice at 500 or an extra row 4.

## Files

**Session A** changes the data and **Session B** reads it. The isolation level is set in Session B.

| Anomaly | Session A (writer) | Session B (reader), one file per level |
| --- | --- | --- |
| Dirty read | `DirtyRead-SessionA.sql`: updates Alice to 0, waits 30 s, then rolls back | `DirtyRead-SessionB.sql` (READ UNCOMMITTED)<br>`DirtyRead-SessionB-ReadCommitted.sql`<br>`DirtyRead-SessionB-RepeatableRead.sql`<br>`DirtyRead-SessionB-Serializable.sql` |
| Non-repeatable read | `NonRepeatableRead-SessionA.sql`: updates Alice to 500 and commits | `NonRepeatableRead-SessionB-ReadUncommitted.sql`<br>`NonRepeatableRead-SessionB.sql` (READ COMMITTED)<br>`NonRepeatableRead-SessionB-RepeatableRead.sql`<br>`NonRepeatableRead-SessionB-Serializable.sql` |
| Phantom read | `PhantomRead-SessionA.sql`: inserts AccountId 4 and commits | `PhantomRead-SessionB-ReadUncommitted.sql`<br>`PhantomRead-SessionB-ReadCommitted.sql`<br>`PhantomRead-SessionB-RepeatableRead.sql`<br>`PhantomRead-SessionB-Serializable.sql` |

The Session B files of the same anomaly are identical except for the `SET TRANSACTION ISOLATION LEVEL` line.

## How to run

You need two PowerShell terminals, both in `D:\thinkSchool\day9`. Each `docker exec … sqlcmd` command opens its own connection, so the two terminals are two separate SQL Server sessions. The password is read from the container's `MSSQL_SA_PASSWORD` variable, so you never type it.

**1. Copy the scripts into the container.** Do this again after you change a script.

```powershell
Get-ChildItem .\Day9\piece1\*.sql | ForEach-Object { docker cp $_.FullName "day8-sqlserver:/tmp/$($_.Name)" }
```

**2. Use this command to run one script.** Replace `<Script>.sql` with the script's name.

```powershell
docker exec day8-sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -W -i /tmp/<Script>.sql'
```

**3. For each test, start the sessions in this order:**

| Anomaly | First | Then, while the first one is still waiting |
| --- | --- | --- |
| Dirty read | Session A, which holds the uncommitted 0 for 30 s | Session B, within about 25 s |
| Non-repeatable read | Session B, which waits 35 s between its two reads | Session A, within about 30 s |
| Phantom read | Session B, which waits 35 s between its two counts | Session A, within about 30 s |

Run `Setup.sql` before each test.

## Notes

- **Why the dirty read order is reversed.** In the dirty read, the writer has to hold its change while the reader reads it. In the other two anomalies, the reader has to be between its two reads while the writer changes the data.
- **The `WAITFOR` delays (30–35 s)** give a person enough time to switch terminals and start the second session.
- **Output appears late.** sqlcmd shows a script's results only when the batch finishes, so Session B's first read is printed together with its second read.
- **Zero is shown as `.00`.** With the `-W` option, sqlcmd prints the value 0.00 as `.00`.
