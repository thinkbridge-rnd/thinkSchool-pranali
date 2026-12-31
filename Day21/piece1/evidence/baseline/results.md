# Day 21 — HybridCache + Stampede Protection

## Baseline Performance Results

**Status:** Completed
**Date:** 31 December 2026
**Project:** Day21/piece1
**Branch:** `feature/day21-hybridcache-stampede`

---

## 1. Objective

Establish the performance of the Quotes API before implementing HybridCache.

The baseline measures API throughput, response latency, HTTP failures and SQL Server query executions.

These results will be compared against the same workload after implementing HybridCache.

## 2. Test Environment

| Component           | Configuration         |
| ------------------- | --------------------- |
| Framework           | .NET 10               |
| Database            | SQL Server 2022       |
| SQL Server version  | 16.0.4335.5           |
| Database name       | Day21LoadDb           |
| API endpoint        | GET /api/quotes/{id}  |
| API URL             | http://localhost:5190 |
| Load-testing tool   | k6 v2.4.0             |
| Load-test execution | Docker                |
| Test data           | 100 quotes            |
| Target request rate | 20 requests/second    |
| Test duration       | 2 minutes per run     |
| Background workers  | Enabled and unchanged |

The Day21 database was created separately to avoid modifying databases belonging to previous assignments.

## 3. Load Test Configuration

The k6 test uses the `constant-arrival-rate` executor.

Configuration:

- Request rate: 20 iterations per second.
- Duration: 2 minutes.
- Quote IDs: Randomly selected between 1 and 100.
- HTTP method: GET.
- Endpoint: `/api/quotes/{id}`.

Each request performs two checks:

1. HTTP response status is 200.
2. Returned quote ID matches the requested ID.

Three official baseline runs were completed using the same configuration.

## 4. Baseline Results

### Run 1

| Metric             |          Result |
| ------------------ | --------------: |
| HTTP requests      |           2,400 |
| Throughput         | 19.9996 req/sec |
| p50 latency        |         8.21 ms |
| p95 latency        |        13.69 ms |
| p99 latency        |        53.36 ms |
| Maximum latency    |       161.81 ms |
| HTTP failure rate  |              0% |
| Dropped iterations |               0 |

### Run 2

| Metric             |          Result |
| ------------------ | --------------: |
| HTTP requests      |           2,400 |
| Throughput         | 19.9990 req/sec |
| p50 latency        |         8.40 ms |
| p95 latency        |        12.82 ms |
| p99 latency        |        37.59 ms |
| Maximum latency    |        85.99 ms |
| HTTP failure rate  |              0% |
| Dropped iterations |               0 |

### Run 3

| Metric             |          Result |
| ------------------ | --------------: |
| HTTP requests      |           2,401 |
| Throughput         | 20.0067 req/sec |
| p50 latency        |         8.00 ms |
| p95 latency        |        14.00 ms |
| p99 latency        |        58.78 ms |
| Maximum latency    |       132.87 ms |
| HTTP failure rate  |              0% |
| Dropped iterations |               0 |

## 5. SQL Server Query Execution Measurement

SQL Server Query Store was used to identify and measure executions of the EF Core quote lookup query.

The identified query:

```sql
(@id int)
SELECT TOP(1)
    [q].[Id],
    [q].[Author],
    [q].[CreatedByUserId],
    [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[Id] = @id
```

**Query ID:** 85

Query Store execution counts:

| Measurement                | Execution Count |
| -------------------------- | --------------: |
| Initial count before Run 1 |           3,768 |
| After Run 1                |           6,168 |
| After Run 2                |           8,568 |
| After Run 3                |          10,969 |

### Database queries per run

| Run       |    Before |      After | Queries executed |
| --------- | --------: | ---------: | ---------------: |
| Run 1     |     3,768 |      6,168 |            2,400 |
| Run 2     |     6,168 |      8,568 |            2,400 |
| Run 3     |     8,568 |     10,969 |            2,401 |
| **Total** | **3,768** | **10,969** |        **7,201** |

The observed database query rate was approximately 20 queries/second.

The database execution count matched the HTTP request count in all three runs.

This establishes that every GET request resulted in a SQL quote lookup during the uncached baseline.

## 6. Consolidated Baseline

The median of the three official runs is used as the baseline reference.

| Metric               |    Baseline |
| -------------------- | ----------: |
| Throughput           | ~20 req/sec |
| Database queries/sec |         ~20 |
| Median p50 latency   |     8.21 ms |
| Median p95 latency   |    13.69 ms |
| Median p99 latency   |    53.36 ms |
| HTTP failure rate    |          0% |
| Dropped iterations   |           0 |

## 7. Observations

1. All three official load tests completed successfully.
2. All HTTP requests returned status 200.
3. All returned quote IDs matched the requested IDs.
4. No HTTP failures occurred.
5. No iterations were dropped during the official runs.
6. SQL Server executed approximately one quote lookup for every HTTP request.
7. The API maintained approximately 20 requests per second across all three runs.

## 8. Conclusion

The uncached baseline has been successfully established.

The current GET-by-ID implementation queries SQL Server for every request, resulting in approximately 20 database queries per second under the tested workload.

These measurements will serve as the reference for evaluating HybridCache.

The next implementation stage will introduce:

- HybridCache with in-memory L1 caching.
- Redis as the distributed L2 cache.
- Built-in stampede protection through HybridCache.
- Cache invalidation where required.

The same load-test configuration will be used after implementation to evaluate changes in database query executions and API response latency.

## 9. Evidence

Evidence files are maintained under:

`Day21/piece1/evidence/baseline/`

Expected evidence:

- `run1-k6.txt`
- `run2-k6.txt`
- `run3-k6.txt`
- `screenshots/baseline-run1.png`
- `screenshots/baseline-run2.png`
- `screenshots/baseline-run3.png`
- `screenshots/sql-query-id-85.png`
- `screenshots/sql-final-execution-count.png`
- `screenshots/database-seed-verification.png`
