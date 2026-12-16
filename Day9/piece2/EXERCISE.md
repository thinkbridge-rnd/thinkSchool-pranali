# Day 9 – Piece 2: Reproduce and Resolve a Deadlock

## Objective

1. Force a classic **two-resource deadlock** between two sessions.
2. Capture the real **deadlock graph** with Extended Events.
3. **Fix** the deadlock by making both sessions lock rows in the same order.

The results are in [Results.md](Results.md).

## Setup

- **Server:** Docker container `day8-sqlserver` (SQL Server 2022).
- **Database:** `Day9ConcurrencyDb`.
- **Table:** `dbo.Accounts`, the same table as Piece 1. Its primary key `AccountId` is the clustered index, so each `UPDATE … WHERE AccountId = n` locks only that one row.
- **Reset:** run `..\piece1\Setup.sql` before every test. It recreates the table with Alice = 1000 and Bob = 1500.

## Files

| File | What it does |
| --- | --- |
| `Deadlock-SessionA.sql` | Moves 100 from Alice to Bob. Locks **row 1**, waits 10 s, then locks **row 2** |
| `Deadlock-SessionB.sql` | Moves 100 from Bob to Alice. Locks **row 2**, waits 10 s, then locks **row 1**. This is the opposite order, which causes the deadlock. It sets `DEADLOCK_PRIORITY LOW`, so it is always the victim |
| `Fixed-SessionB.sql` | The same transfer as `Deadlock-SessionB.sql`, but it locks **row 1 first, then row 2**, the same order as Session A |
| `CaptureDeadlockGraph.sql` | Reads the newest deadlock graph from the built-in `system_health` Extended Events session |
| `evidences/` | The real output of every run, plus `deadlock.xdl` |

**Why there is no `Fixed-SessionA.sql`:** Session A already locks row 1 and then row 2, so it is reused unchanged for the fix.

## How to run

Use two PowerShell terminals, both in `D:\thinkSchool\day9`.

**1. Copy the scripts into the container:**

```powershell
Get-ChildItem .\Day9\piece1\Setup.sql, .\Day9\piece2\*.sql | ForEach-Object { docker cp $_.FullName "day8-sqlserver:/tmp/$($_.Name)" }
```

**2. Use this command to run one script.** Replace `<Script>.sql` with the script's name.

```powershell
docker exec day8-sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -W -i /tmp/<Script>.sql'
```

**3. Reproduce the deadlock**
1. Run `Setup.sql`.
2. **Terminal 1:** run `Deadlock-SessionA.sql`.
3. **Terminal 2:** within about 8 s, run `Deadlock-SessionB.sql`.

What you should see:
- Session A commits.
- Session B gets `Msg 1205 … chosen as the deadlock victim`.

**4. Capture the deadlock graph.** The `-y 0` option prints the whole XML. The file is written inside the container and then copied out, so PowerShell doesn't change its encoding.

```powershell
docker exec day8-sqlserver bash -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -y 0 -i /tmp/CaptureDeadlockGraph.sql > /tmp/deadlock.xdl'
docker cp day8-sqlserver:/tmp/deadlock.xdl .\Day9\piece2\evidences\deadlock.xdl
```

Open `deadlock.xdl` in SSMS to see the graph.

**5. Run the fix**
1. Run `Setup.sql`.
2. **Terminal 1:** run `Deadlock-SessionA.sql`.
3. **Terminal 2:** within about 8 s, run `Fixed-SessionB.sql`.

What you should see:
- Both sessions commit, with no error 1205.
- The balances return to Alice 1000 and Bob 1500.

**6. Reset:** run `Setup.sql` once more.

## Notes

- **Why the graph comes from `system_health`.** This Extended Events session is built into SQL Server and already records every deadlock. Reading it changes nothing on the server. Trace flag 1222 would need a server-wide setting.
- **The capture script sets `QUOTED_IDENTIFIER ON`.** sqlcmd turns it off by default, but the XML method `.query()` needs it.
- **Linux sqlcmd has no `:XML ON` mode.** That is why the capture uses `-y 0` instead.
- **Detection can take a few seconds.** SQL Server checks for deadlocks about every 5 seconds, so the 1205 error can appear a few seconds after the circle forms.
