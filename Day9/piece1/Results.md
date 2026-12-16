# Day 9 – Piece 1: Results

All values below come from the files in `evidences/`.

- **Server:** SQL Server 2022, container `day8-sqlserver`.
- **Database:** `Day9ConcurrencyDb`, with `READ_COMMITTED_SNAPSHOT` OFF (`evidences/00-database-settings.txt`).
- **Data:** each test started from `Setup.sql`, with Alice at 1000.00 and 3 accounts.

## Final table

| Anomaly | READ UNCOMMITTED | READ COMMITTED | REPEATABLE READ | SERIALIZABLE | **Lowest level that prevents it** |
| --- | --- | --- | --- | --- | --- |
| Dirty read | Occurs | Prevented | Prevented | Prevented | **READ COMMITTED** |
| Non-repeatable read | Occurs | Occurs | Prevented | Prevented | **REPEATABLE READ** |
| Phantom read | Occurs | Occurs | Occurs | Prevented | **SERIALIZABLE** |

## 1. Dirty read

Session A set Alice's balance to 0, held it uncommitted for 30 s, and then rolled back. Session B read Alice 5 s after A started.

| Level | Session B read | Did B wait? | Result | Evidence |
| --- | --- | --- | --- | --- |
| READ UNCOMMITTED | **0.00** (shown as `.00`) | No, read at once | **Dirty read**: B saw a value that was never committed | `01-dirty-read-read-uncommitted.txt` |
| READ COMMITTED | 1000.00 | Yes, about 25 s, until A rolled back | Prevented | `02-dirty-read-read-committed.txt` |
| REPEATABLE READ | 1000.00 | Yes, about 26 s | Prevented | `03-dirty-read-repeatable-read.txt` |
| SERIALIZABLE | 1000.00 | Yes, about 25 s | Prevented | `04-dirty-read-serializable.txt` |

**Why:** A's update holds an **exclusive (X) lock** on Alice's row.
- READ UNCOMMITTED reads without asking for a lock, so it sees the uncommitted 0.
- Every higher level needs a **shared (S) lock** to read. It has to wait until A's X lock is released, and then it sees the committed value.

## 2. Non-repeatable read

Session B read Alice twice inside one transaction, 35 s apart. Session A changed Alice to 500 and committed 5 s after B started.

| Level | First read | Second read | Session A | Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| READ UNCOMMITTED | 1000.00 | **500.00** | Finished at once | **Non-repeatable read** | `12-non-repeatable-read-read-uncommitted.txt` |
| READ COMMITTED | 1000.00 | **500.00** | Finished at once | **Non-repeatable read** | `05-non-repeatable-read-read-committed.txt` |
| REPEATABLE READ | 1000.00 | 1000.00 | **Waited 30 s**, until B committed | Prevented | `06-non-repeatable-read-repeatable-read.txt` |
| SERIALIZABLE | 1000.00 | 1000.00 | **Waited 31 s**, until B committed | Prevented | `07-non-repeatable-read-serializable.txt` |

**Why:**
- READ UNCOMMITTED takes no S lock at all, so nothing stops A from changing the row between B's two reads.
- READ COMMITTED releases its S lock as soon as each read finishes, so A can change the row between B's two reads.
- REPEATABLE READ and SERIALIZABLE **keep the S lock until the transaction ends**, so A's update has to wait.

## 3. Phantom read

Session B counted the accounts with `AccountId BETWEEN 1 AND 10` twice, 35 s apart. Session A inserted AccountId 4 and committed 5 s after B started.

| Level | First count | Second count | Session A | Result | Evidence |
| --- | --- | --- | --- | --- | --- |
| READ UNCOMMITTED | 3 | **4** | Finished at once | **Phantom read** | `08-phantom-read-read-uncommitted.txt` |
| READ COMMITTED | 3 | **4** | Finished at once | **Phantom read** | `09-phantom-read-read-committed.txt` |
| REPEATABLE READ | 3 | **4** | Finished at once | **Phantom read** | `10-phantom-read-repeatable-read.txt` |
| SERIALIZABLE | 3 | 3 | **Waited 30 s**, until B committed | Prevented | `11-phantom-read-serializable.txt` |

**Why:**
- REPEATABLE READ locks only the rows that **already exist** (1, 2 and 3). The empty space where row 4 goes is not locked, so A can insert it.
- SERIALIZABLE also takes **key-range locks** on the whole range B read, gaps included. A's insert has to wait.

## Findings

1. Each level higher up prevents one more anomaly. The cost is that sessions **hold locks longer and wait for each other more** (Session A was blocked for about 30 s in the "prevented" cases).
2. READ COMMITTED is SQL Server's default level. It prevents dirty reads but not non-repeatable or phantom reads.
3. Choose the lowest level that protects what the transaction needs. For example, use SERIALIZABLE only when the transaction depends on a range of rows staying the same, such as checking that no booking exists before inserting one.
