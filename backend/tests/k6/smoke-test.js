import http from 'k6/http';
import { check, sleep } from 'k6';
import { Rate } from 'k6/metrics';

// Custom metric to guard against zero-sample passes
export const iterationCompleted = new Rate('iteration_completed');

export const options = {
  vus: 1,
  duration: '10s',
  thresholds: {
    // Fail if error rate exceeds 0% in smoke test
    http_req_failed: ['rate==0'],
    // 95% of requests must complete under 250ms
    http_req_duration: ['p(95)<250'],
    // 100% of functional assertions must pass
    checks: ['rate==1.0'],
    // Ensure the scenario executed at least 1 iteration
    iteration_completed: ['rate>0'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';

export default function () {
  // 1. Health Probe
  const healthRes = http.get(`${BASE_URL}/health/live`);
  const healthPass = check(healthRes, {
    'health live status is 200': (r) => r.status === 200,
  });

  // 2. Swagger / OpenAPI Contract Availability
  const swaggerRes = http.get(`${BASE_URL}/swagger/v1/swagger.json`);
  const swaggerPass = check(swaggerRes, {
    'swagger json is 200 or 404 in prod': (r) => r.status === 200 || r.status === 404,
  });

  // 3. Unauthenticated Access Protection (Must return 401 Unauthorized)
  const unauthRes = http.get(`${BASE_URL}/api/projects`, {
    responseCallback: http.expectedStatuses(401),
  });
  const unauthPass = check(unauthRes, {
    'unauthenticated /api/projects returns 401': (r) => r.status === 401,
  });

  iterationCompleted.add(healthPass && swaggerPass && unauthPass);
  sleep(1);
}
