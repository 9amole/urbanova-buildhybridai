# URBANOVA k6 Load & Performance Testing Suite

This directory contains automated performance, smoke, and load test scripts for the URBANOVA Backend API built with [k6](https://k6.io/).

---

## 1. Prerequisites & Installation

### Windows (Winget or Chocolatey)
```powershell
winget install k6 --source winget
# or
choco install k6
```

### macOS (Homebrew)
```bash
brew install k6
```

### Linux (Debian/Ubuntu)
```bash
sudo gpg -k
sudo gpg --no-default-keyring --keyring /usr/share/keyrings/k6-archive-keyring.gpg --keyserver hkp://keyserver.ubuntu.com:80 --recv-keys C5AD17C747E3415A3642D57D77C6C491D6AC1D69
echo "deb [signed-by=/usr/share/keyrings/k6-archive-keyring.gpg] https://dl.k6.io/deb stable main" | sudo tee /etc/apt/sources.list.d/k6.list
sudo apt-get update
sudo apt-get install k6
```

---

## 2. Test Scripts

### A. Smoke Test (`smoke-test.js`)
Quick verification test run with 1 VU for 10 seconds to validate connectivity, health probes, Swagger availability, and unauthenticated access rejection (401).

```powershell
k6 run backend/tests/k6/smoke-test.js
```

Override API target:
```powershell
k6 run -e BASE_URL=http://localhost:5202 backend/tests/k6/smoke-test.js
```

### B. Authenticated Load Test (`load-test.js`)
Simulates realistic urban planner user journeys across key transactional endpoints:
1. **Setup Phase (`setup()`)**: Authenticates test user once before VUs start to acquire a valid JWT Bearer session, preventing false-positive violations against security rate limiters (`auth-register` 10/min/IP).
2. **Project Listing & Creation**: Concurrent project creation with SLA measurement (`POST /api/projects`).
3. **Project Retrieval & Recommendations**: Fetch project details and query recommendations (`GET /api/projects/{id}/recommendations`).
4. **Session Inspection**: Verifies active sessions list (`GET /api/auth/sessions`).

Ramps up from 1 to 10 concurrent Virtual Users (VUs) over 1m 50s with strict SLAs:
- `http_req_duration`: p(95) < 400ms, p(99) < 1000ms
- `http_req_failed`: < 1%
- `project_creation_duration`: p(95) < 500ms
- `checks`: > 98%

```powershell
k6 run -e BASE_URL=http://localhost:5202 backend/tests/k6/load-test.js
```

---

## 3. Thresholds & SLA Summary

| Metric | Threshold | Actual Benchmark (10 VUs) | Status |
| :--- | :--- | :--- | :--- |
| `http_req_failed` | `< 0.01` (< 1%) | **0.00%** (0 / 2,766 failed) | **PASSED** |
| `http_req_duration (p95)` | `p(95) < 400ms` | **245.46ms** | **PASSED** |
| `http_req_duration (p99)` | `p(99) < 1000ms` | **321.27ms** | **PASSED** |
| `project_creation_duration` | `p(95) < 500ms` | **232.00ms** | **PASSED** |
| `checks` | `rate > 0.98` (> 98%) | **100.00%** (3,318 / 3,318) | **PASSED** |
| `iteration_completed` | `rate > 0` | **100.00%** (553 / 553) | **PASSED** |
