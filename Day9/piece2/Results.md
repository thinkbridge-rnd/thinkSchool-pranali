# Day 9 – Piece 2: Results

All values below come from the files in `evidences/`.

- **Server:** SQL Server 2022 (16.0.4335.5), container `day8-sqlserver`.
- **Database:** `Day9ConcurrencyDb`.
- **Data:** each run started from `piece1/Setup.sql`, with Alice = 1000 and Bob = 1500.

## 1. The deadlock

Session A started at 12:09:30. Session B started 3 s later, at 12:09:33.

| Time | Session A (spid 52) | Session B (spid 53, `DEADLOCK_PRIORITY LOW`) |
| --- | --- | --- |
| 12:09:30 | Updates row 1 and holds an **X lock on row 1** | |
| 12:09:33 | | Updates row 2 and holds an **X lock on row 2** |
| ~12:09:40 | Tries to update row 2 and **waits for B** | |
| ~12:09:43 | | Tries to update row 1 and **waits for A**. Each session now waits for the other |
| 12:09:47 | The lock is granted, A commits | **Chosen as the victim**, and its transaction is rolled back |

**Victim message** (`evidences/02-deadlock-session-b.txt`):

```
Msg 1205, Level 13, State 51, Server c23daf13680b, Line 14
Transaction (Process ID 53) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.
```

**Result:** only A's transfer was saved, leaving Alice 900 and Bob 1600 (`evidences/01-deadlock-session-a.txt`). B's change was undone.

## 2. Deadlock graph

`evidences/deadlock.xdl` is the real report from the built-in `system_health` Extended Events session. Its event time is 06:39:47 UTC, which is 12:09:47 local time, the same moment as the run above. Open it in SSMS to see the picture.

What the graph contains:

| Item | Value |
| --- | --- |
| Victim | `processa0041bc28`, which is **spid 53 = Session B**, priority −5 (LOW) |
| Process spid 52 (Session A) | waits for an **X** lock on a key of `dbo.Accounts` (row 2) |
| Process spid 53 (Session B) | waits for an **X** lock on a key of `dbo.Accounts` (row 1) |
| Resource 1 | `keylock` on the primary key: **owner** Session A (X), **waiter** Session B (X) |
| Resource 2 | `keylock` on the primary key: **owner** Session B (X), **waiter** Session A (X) |

The two resources form a circle: each session owns the lock that the other one is waiting for.

## 3. The fix: consistent lock ordering

`Fixed-SessionB.sql` makes the same transfer as before, Bob to Alice. The only change is the order: it updates **row 1 first, then row 2**, the same order as Session A.

| | Deadlock run | Fixed run |
| --- | --- | --- |
| Session A | Committed | Committed (`03-fixed-session-a.txt`) |
| Session B | **Error 1205**, rolled back | Committed. It waited on row 1 until A finished, then continued (`04-fixed-session-b.txt`) |
| Final balances | Alice 900, Bob 1600 (only A's transfer) | **Alice 1000, Bob 1500** (both transfers) |
| Deadlock reports in `system_health` | 1 | **Still 1**, so no new deadlock (`05-deadlock-report-count.txt`) |

**Why it works:** when every transaction locks rows in the same order, the session that arrives second waits for the first one to finish instead of holding a row the first one needs. A circle of waiting can never form.

## Findings

1. A deadlock is not the same as ordinary blocking.
   - **Blocking** ends when the other session commits.
   - **A deadlock** can never end by itself, so SQL Server has to cancel one session.
2. The victim's work is lost. The application should either avoid deadlocks, here with a fixed lock order, or catch error 1205 and run the transaction again.
3. The fix didn't remove waiting. Session B still waited for Session A to commit; from the start and end times in the evidence files, that was roughly 7–8 s. It removed only the **circle**, so both transactions now finish.
