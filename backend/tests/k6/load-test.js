import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Rate, Trend, Counter } from 'k6/metrics';

// Custom metrics for granular audit tracking
export const iterationCompleted = new Rate('iteration_completed');
export const trendAuthRead = new Trend('trend_auth_read');
export const trendProjectCrud = new Trend('trend_project_crud');
export const trendFileUpload = new Trend('trend_file_upload');
export const trendGeometryExtract = new Trend('trend_geometry_extract');
export const errorCounter = new Counter('error_count');

// Multi-stage realistic concurrency: 1 -> 5 -> 10 -> 25 -> 50 VUs
export const options = {
  scenarios: {
    modules_load_test: {
      executor: 'ramping-vus',
      startVUs: 1,
      stages: [
        { duration: '10s', target: 5 },   // Ramp to 5 VUs
        { duration: '15s', target: 10 },  // Ramp to 10 VUs
        { duration: '15s', target: 25 },  // Ramp to 25 VUs
        { duration: '20s', target: 50 },  // Peak at 50 VUs
        { duration: '10s', target: 0 },   // Ramp-down
      ],
      gracefulRampDown: '5s',
    },
  },
  thresholds: {
    // Overall failure rate must stay below 2%
    http_req_failed: ['rate<0.02'],
    // SLA thresholds
    http_req_duration: ['p(95)<300', 'p(99)<500'],
    trend_auth_read: ['p(95)<200'],
    trend_project_crud: ['p(95)<300'],
    trend_geometry_extract: ['p(95)<300'],
    checks: ['rate>0.98'],
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5202';

// Valid GeoJSON test payload
const GEOJSON_PAYLOAD = JSON.stringify({
  type: 'FeatureCollection',
  crs: { type: 'name', properties: { name: 'EPSG:4326' } },
  features: [
    {
      type: 'Feature',
      properties: { name: 'Audit Sector A', zone: 'Urban' },
      geometry: {
        type: 'Polygon',
        coordinates: [
          [
            [31.23, 30.04],
            [31.25, 30.04],
            [31.25, 30.06],
            [31.23, 30.06],
            [31.23, 30.04],
          ],
        ],
      },
    },
  ],
});

/**
 * Setup provision a dedicated user pool for each VU to ensure tenant isolation
 * and eliminate token contention without triggering rate limits during the test run.
 */
export function setup() {
  const maxVUs = 50;
  const tokens = [];
  const timestamp = Date.now();

  for (let i = 1; i <= maxVUs; i++) {
    const email = `k6-pool-${timestamp}-${i}@urbanova.io`;
    const password = 'K6_Password!123';

    const regRes = http.post(
      `${BASE_URL}/api/auth/register`,
      JSON.stringify({ email, password, companyName: `K6 Firm ${timestamp} ${i}` }),
      {
        headers: {
          'Content-Type': 'application/json',
          'X-Test-Remote-Ip': `10.50.${Math.floor(i / 250)}.${(i % 250) + 1}`,
        },
      }
    );

    let token = null;
    if (regRes.status === 201 || regRes.status === 200) {
      try {
        token = regRes.json('accessToken');
      } catch (_) {}
    }

    if (!token) {
      const loginRes = http.post(
        `${BASE_URL}/api/auth/login`,
        JSON.stringify({ email, password }),
        {
          headers: {
            'Content-Type': 'application/json',
            'X-Test-Remote-Ip': `10.50.${Math.floor(i / 250)}.${(i % 250) + 1}`,
          },
        }
      );
      if (loginRes.status === 200) {
        token = loginRes.json('accessToken');
      }
    }

    tokens.push(token);
  }

  const validTokens = tokens.filter((t) => t != null);
  if (validTokens.length === 0) {
    throw new Error('Failed to provision user tokens during setup');
  }

  return { tokens: validTokens };
}

export default function (data) {
  const tokens = data ? data.tokens : [];
  const token = tokens.length > 0 ? tokens[(__VU - 1) % tokens.length] : null;

  if (!token) {
    errorCounter.add(1);
    iterationCompleted.add(false);
    sleep(1);
    return;
  }

  const authHeaders = {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${token}`,
  };

  let allChecksPassed = true;

  // 1. Module 1: Lightweight Authenticated Reads
  group('Module 1: Auth & Sessions', function () {
    const t0 = Date.now();
    const sessionsRes = http.get(`${BASE_URL}/api/auth/sessions`, { headers: authHeaders });
    trendAuthRead.add(Date.now() - t0);

    const sPass = check(sessionsRes, {
      'sessions returned 200': (r) => r.status === 200,
      'has session rows': (r) => {
        try {
          return Array.isArray(r.json()) && r.json().length > 0;
        } catch (_) {
          return false;
        }
      },
    });
    allChecksPassed = allChecksPassed && sPass;

    const t1 = Date.now();
    const usersRes = http.get(`${BASE_URL}/api/users`, { headers: authHeaders });
    trendAuthRead.add(Date.now() - t1);

    const uPass = check(usersRes, {
      'users directory returned 200': (r) => r.status === 200,
    });
    allChecksPassed = allChecksPassed && uPass;
  });

  // 2. Module 2: Project Management
  let projectId = null;
  group('Module 2: Projects', function () {
    // List projects
    const tList = Date.now();
    const listRes = http.get(`${BASE_URL}/api/projects?page=1&pageSize=10`, { headers: authHeaders });
    trendProjectCrud.add(Date.now() - tList);

    const lPass = check(listRes, {
      'list projects returned 200': (r) => r.status === 200,
    });
    allChecksPassed = allChecksPassed && lPass;

    // Create project with valid site definition
    const projectPayload = JSON.stringify({
      name: `K6 Audit Project ${__VU}_${__ITER}_${Date.now()}`,
      description: 'Concurrent load verification project',
      site: {
        address: 'Downtown Sector 4',
        city: 'Cairo',
        country: 'Egypt',
        latitude: 30.0444,
        longitude: 31.2357,
        crs: 'EPSG:4326',
        areaM2: 25000.0,
        boundaryGeoJson: '{"type":"Polygon","coordinates":[[[31.23,30.04],[31.24,30.04],[31.24,30.05],[31.23,30.05],[31.23,30.04]]]}',
      },
      projectType: 'UrbanRenewal',
      analysisObjective: 'Microclimate Optimization',
    });

    const tCreate = Date.now();
    const createRes = http.post(`${BASE_URL}/api/projects`, projectPayload, { headers: authHeaders });
    trendProjectCrud.add(Date.now() - tCreate);

    const cPass = check(createRes, {
      'create project returned 201': (r) => r.status === 201,
      'project id is valid': (r) => {
        try {
          const body = r.json();
          if (body && body.id) {
            projectId = body.id;
            return true;
          }
          return false;
        } catch (_) {
          return false;
        }
      },
    });
    allChecksPassed = allChecksPassed && cPass;

    if (projectId) {
      // Get project details with summary
      const tGet = Date.now();
      const getRes = http.get(`${BASE_URL}/api/projects/${projectId}`, { headers: authHeaders });
      trendProjectCrud.add(Date.now() - tGet);

      const gPass = check(getRes, {
        'get project returned 200': (r) => r.status === 200,
        'summary is populated': (r) => {
          try {
            return r.json('summary') !== null;
          } catch (_) {
            return false;
          }
        },
      });
      allChecksPassed = allChecksPassed && gPass;

      // Check project readiness (Initial: should be false because no engineering files exist yet)
      const tReady1 = Date.now();
      const readyRes1 = http.get(`${BASE_URL}/api/projects/${projectId}/readiness`, { headers: authHeaders });
      trendProjectCrud.add(Date.now() - tReady1);

      const r1Pass = check(readyRes1, {
        'initial readiness returned 200': (r) => r.status === 200,
        'initial isReady is false': (r) => {
          try {
            return r.json('isReady') === false && r.json('hasValidSite') === true;
          } catch (_) {
            return false;
          }
        },
      });
      allChecksPassed = allChecksPassed && r1Pass;
    }
  });

  // 3. Module 3: File Ingestion & Geometry Processing
  if (projectId) {
    let fileId = null;
    group('Module 3: Ingestion & Geometry', function () {
      // Upload valid GeoJSON file via multipart form-data
      const boundary = `--------------------------k6_${Date.now()}`;
      const multipartBody =
        `--${boundary}\r\n` +
        `Content-Disposition: form-data; name="file"; filename="k6-zone-${__VU}-${__ITER}.geojson"\r\n` +
        `Content-Type: application/geo+json\r\n\r\n` +
        `${GEOJSON_PAYLOAD}\r\n` +
        `--${boundary}--\r\n`;

      const tUpload = Date.now();
      const uploadRes = http.post(`${BASE_URL}/api/projects/${projectId}/files`, multipartBody, {
        headers: {
          'Content-Type': `multipart/form-data; boundary=${boundary}`,
          Authorization: `Bearer ${token}`,
        },
      });
      trendFileUpload.add(Date.now() - tUpload);

      const upPass = check(uploadRes, {
        'file upload returned 201': (r) => r.status === 201,
        'file validationStatus is Valid': (r) => {
          try {
            const body = r.json();
            if (body && body.id && body.validationStatus === 'Valid') {
              fileId = body.id;
              return true;
            }
            return false;
          } catch (_) {
            return false;
          }
        },
      });
      allChecksPassed = allChecksPassed && upPass;

      if (fileId) {
        // List project files
        const listFilesRes = http.get(`${BASE_URL}/api/projects/${projectId}/files`, { headers: authHeaders });
        const lfPass = check(listFilesRes, {
          'list files returned 200': (r) => r.status === 200,
          'file list contains uploaded file': (r) => {
            try {
              const body = r.json();
              return Array.isArray(body) && body.some((f) => f.id === fileId);
            } catch (_) {
              return false;
            }
          },
        });
        allChecksPassed = allChecksPassed && lfPass;

        // Get file details
        const getFileRes = http.get(`${BASE_URL}/api/files/${fileId}`, { headers: authHeaders });
        const gfPass = check(getFileRes, {
          'get file returned 200': (r) => r.status === 200,
        });
        allChecksPassed = allChecksPassed && gfPass;

        // Extract geometry
        const tGeom = Date.now();
        const extractRes = http.post(`${BASE_URL}/api/files/${fileId}/extract-geometry`, null, {
          headers: authHeaders,
        });
        trendGeometryExtract.add(Date.now() - tGeom);

        const egPass = check(extractRes, {
          'extract geometry returned 200': (r) => r.status === 200,
          'geometry features extracted': (r) => {
            try {
              const geom = r.json();
              return geom && geom.featureCount > 0 && Array.isArray(geom.polygons);
            } catch (_) {
              return false;
            }
          },
        });
        allChecksPassed = allChecksPassed && egPass;

        // Re-check readiness (should now be true: HasValidSite && HasValidFile)
        const readyRes2 = http.get(`${BASE_URL}/api/projects/${projectId}/readiness`, { headers: authHeaders });
        const r2Pass = check(readyRes2, {
          'updated readiness returned 200': (r) => r.status === 200,
          'updated isReady is true': (r) => {
            try {
              return r.json('isReady') === true && r.json('hasValidFile') === true;
            } catch (_) {
              return false;
            }
          },
        });
        allChecksPassed = allChecksPassed && r2Pass;
      }
    });
  }

  // 4. Negative Scenario Check
  group('Negative Checks', function () {
    const notFoundRes = http.get(`${BASE_URL}/api/projects/00000000-0000-0000-0000-000000000000`, {
      headers: authHeaders,
      responseCallback: http.expectedStatuses(404),
    });
    const nfPass = check(notFoundRes, {
      'non-existent project returns 404': (r) => r.status === 404,
    });
    allChecksPassed = allChecksPassed && nfPass;
  });

  if (!allChecksPassed) {
    errorCounter.add(1);
  }
  iterationCompleted.add(allChecksPassed);
  sleep(0.5);
}
