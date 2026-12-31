import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://host.docker.internal:5190';
const RATE = Number(__ENV.RATE || 50);
const DURATION = __ENV.DURATION || '2m';
const QUOTE_COUNT = Number(__ENV.QUOTE_COUNT || 100);

export const options = {
    scenarios: {
        quote_reads: {
            executor: 'constant-arrival-rate',
            rate: RATE,
            timeUnit: '1s',
            duration: DURATION,
            preAllocatedVUs: 20,
            maxVUs: 100,
        },
    },

    summaryTrendStats: [
        'min',
        'med',
        'avg',
        'p(95)',
        'p(99)',
        'max',
    ],

    thresholds: {
        http_req_failed: ['rate<0.01'],
        checks: ['rate>0.99'],
    },
};

export default function () {
    const id = 1 + Math.floor(Math.random() * QUOTE_COUNT);

    const response = http.get(
        `${BASE_URL}/api/quotes/${id}`,
        {
            tags: {
                name: 'GET /api/quotes/{id}',
            },
        }
    );

    check(response, {
        'status is 200': (r) => r.status === 200,
        'returned quote ID matches': (r) =>
            r.status === 200 && r.json('id') === id,
    });
}