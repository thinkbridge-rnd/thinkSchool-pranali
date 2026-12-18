// Day 11 – load test for the deliberately slow endpoint
//   GET /api/authors/slow?authorCount=50
//
// Target: the API started with the `profiling` launch profile (Release build,
// SQL logging and OpenTelemetry export off) on http://localhost:5184.
// Override the base URL with the BASE_URL environment variable, e.g. from Docker:
//   -e BASE_URL=http://host.docker.internal:5184
//
// Load profile (conservative, for a local SQL Server container):
//   Stage 1 "warmup"  : 1 virtual user for 30 s. Warms the JIT, the connection pool
//                       and SQL Server's buffer pool / plan cache. Not part of the result.
//   (10 s pause)      : lets the last warm-up request finish, so the stages never overlap.
//   Stage 2 "measure" : 5 virtual users for 2 min, each sending the next request as soon
//                       as the previous one returns (no sleep: a closed model with at most
//                       5 requests in flight). Only these requests are reported as results.
//
// Results to read from the summary (lines tagged {scenario:measure}):
//   http_req_duration{scenario:measure}  med (= p50), p(90), p(95), p(99)
//   http_reqs{scenario:measure}          request count
//   http_req_failed{scenario:measure}    failure rate
//   checks{scenario:measure}             share of passed checks

import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:5184').replace(/\/+$/, '');
const AUTHOR_COUNT = 50;
const TARGET_URL = `${BASE_URL}/api/authors/slow?authorCount=${AUTHOR_COUNT}`;

export const options = {
  scenarios: {
    warmup: {
      executor: 'constant-vus',
      vus: 1,
      duration: '30s',
      gracefulStop: '10s',
    },
    measure: {
      executor: 'constant-vus',
      vus: 5,
      duration: '2m',
      startTime: '40s', // 30 s warm-up + up to 10 s graceful stop
      gracefulStop: '30s',
    },
  },

  // Show p50 (med), p90, p95 and p99 for every duration metric.
  summaryTrendStats: ['min', 'med', 'avg', 'p(90)', 'p(95)', 'p(99)', 'max', 'count'],

  thresholds: {
    // Correctness only: the run is invalid if requests fail or return the wrong data.
    'http_req_failed{scenario:measure}': ['rate<0.01'],
    'checks{scenario:measure}': ['rate>0.99'],

    // No latency target is set: this exercise measures a baseline, it does not test one.
    // These always-true thresholds only make k6 print the "measure" values separately
    // from the warm-up in the end-of-test summary.
    'http_req_duration{scenario:measure}': ['max>=0'],
    'http_reqs{scenario:measure}': ['count>=0'],
  },
};

export default function () {
  const res = http.get(TARGET_URL, {
    tags: { name: 'GET /api/authors/slow?authorCount=50' },
  });

  check(res, {
    'status is 200': (r) => r.status === 200,
    'requestedAuthors is 50': (r) => {
      try {
        return r.json('requestedAuthors') === AUTHOR_COUNT;
      } catch (e) {
        return false;
      }
    },
  });
}
