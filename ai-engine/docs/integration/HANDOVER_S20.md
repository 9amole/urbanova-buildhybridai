# Engine service hand-over (S20)

**From:** CTO / engine team · **To:** backend lead · **Contract:** 2.0 (final for S20)
**Image to deploy:** `ghcr.io/urbanoova/urbanova-engine:sha-bf47420` · **Repository:** `Urbanoova/urbanova-1.1`, branch `main`

---

## 1. In short

- **The engine is ready to integrate.** All ten routes are live in a container image that CI builds, tests, scans and
  publishes. Your job worker calls it over a private network with `X-Service-Key` (ADR-003).
- **Nothing breaks for you.** Since your baseline (`8c0c0b0`) the contract only gained additions (§3). Code you wrote
  against the mock or `8c0c0b0` still works unchanged.
- **It has been tested end to end on a realistic project** (case study NC-01, New Cairo, 17 buildings, 9.6 ha), driven
  the way your worker will drive it, both on a local service and through the published container. That test found
  three real problems, now fixed (§2.3).
- **What we need from you:** switch the worker from the mock to the image, confirm mock and real give the same
  answers (the S20 checkpoint), then run a full job from the React app to SQL Server (B2–B4). The checklist is in §4.

---

## 2. What the engine team did

### 2.1 Built (stage S20, steps 1–9)

| Step | Commit | What it gives you |
|---|---|---|
| 1 | `792f20d` | Contract 2.0: JSON Schemas, OpenAPI, a real example for every route, **mock mode** |
| 2 | `7ba2fe5` | The optimiser reports its search; per-tenant caches with safe writes; the shape model is hash-checked before loading |
| 3 | `8d42852` | Service skeleton: key check, one error shape, readiness, logs without client data, graceful shutdown |
| 4 | `cd9f4ab` | Live `analyse`: 840 s deadline, 2 analyses at once, cancellation on disconnect, files written to S3 |
| 5 | `0fdce25` | Live `extract-plan` and `extract-rules`, with OCR of scanned PDFs inside a time budget |
| 6 | `8c0c0b0` | Live AI routes (`insights`, `ask`, `chat`, `what-if`) and `report` (PDF in English and Arabic) |
| 7+8 | `9473dfc`, `3073873` | The container image and CI (below) |
| 9 | `3c0ef09` | Contract marked final for S20; hand-over documents |

### 2.2 How the image is built and checked

Every push to `main` runs `.github/workflows/ci.yml`, and the image is published only when all of it passes:

- the full test suite (623 tests) on Linux with Tesseract, in 3 parallel parts;
- a secret scan of every tracked file;
- a **contract guard**: a change to `schemas/` or `examples/service/` fails unless `docs/INTEGRATION_CONTRACT.md`
  changes too, so you always see contract changes;
- the image is built, started **read-only** with a throwaway key, and a smoke test runs against it (health,
  readiness with Tesseract, an analysis, OCR of a scanned PDF, both reports, a wrong key refused);
- a vulnerability scan that fails on any critical issue that has a fix.

**The image:** Python 3.11 (base pinned by digest), Tesseract with Arabic and English, runs as a non-root user
(uid 10001), writes only to `/tmp` and `/var/lib/urbanova`, about 1.3 GB. Tags: `:sha-<commit>` for every push to
`main`, `:main` (moves), `:v<version>` for releases.

### 2.3 End-to-end test on a realistic project

`scripts/e2e_project.py` plays your worker on project NC-01: it reads the CAD drawing (DXF), reviews it, reads the
planning PDF and a scanned copy by OCR, verifies the rules, analyses a baseline and an alternative in one request,
calls the AI routes and what-if, builds both reports, and checks the contract's errors and the sha256 of every stored
file. Expected answers come from the case study, not from the service.

| Run | Result |
|---|---|
| Local service, live data, real AI | **85 of 85** checks; AI answers on all four AI routes; analysis 92–99 s |
| **Published container** on GitHub (workflow `e2e`, image `bf47420`, read-only, live data) | **80 of 80** checks; analysis 149 s (AI not enabled there yet, so the AI routes were checked for their stated fallback) |

**What the test found, all fixed in the image above:**
1. **AI answers never appeared on a project of realistic size.** The evidence sent to the AI was too large for the
   free models (HTTP 413). It now has a size budget (AI evidence version `ev-3`).
2. **The analysis was close to its deadline:** up to 806 s of 840 s. It is now about 100–150 s for the same project,
   with the same results. A time budget also stops the optimiser before the deadline (§3).
3. **The AI's one retry did not fit either.** It now resends only the original request plus short notes.

Details: `case_studies/new_cairo_nc01/CASE_STUDY.md` §7 and `docs/VERIFICATION.md` (S20).

---

## 3. What changed since your baseline `8c0c0b0`

All additive. **Nothing to change on your side**, but two things are worth showing to users.

| Change | Where | What it means for you |
|---|---|---|
| **Time budget for intervention options** | contract Part A, `analyse`; schema `SearchReport.mode` | If an analysis runs long, it still returns **200** before the deadline. Then: `interventions` is `partial` with a warning; a search that was cut reports `mode: capped` with a note; hotspots not reached are listed in `not_optimised`. Show the warning; don't treat it as a failure. |
| **AI evidence version `ev-3`** | contract §7; `examples/service/ai_insights.response.json` | `pack_version` and `pack_hash` in AI answers changed. Store them as before. Nothing else changes. |
| **Cancellation between options** | service | A 504 now frees the engine within seconds instead of finishing the optimiser. |

---

## 4. What you need to do

### Step 1. Get the image

The package is private to the `Urbanoova` organisation. You'll get **read** access. Log in with your own GitHub account and
a personal token with `read:packages` (your token stays with you; don't share it):

```bash
docker login ghcr.io -u <your GitHub user>
docker pull ghcr.io/urbanoova/urbanova-engine:sha-bf47420
```

Always deploy a `:sha-<commit>` tag, never `:main`, so you know exactly which code runs.

### Step 2. Run it

```bash
docker run -d --name urbanova-engine -p 8080:8080 \
  --read-only --tmpfs /tmp -v urbanova-data:/var/lib/urbanova --stop-timeout 130 \
  -e URBANOVA_SERVICE_KEYS="<key from the secret store>" \
  -e URBANOVA_FILESTORE=s3 -e URBANOVA_S3_BUCKET=urbanova-staging \
  -e URBANOVA_S3_REGION=<region> -e URBANOVA_S3_ENDPOINT=<only for a non-AWS store> \
  -e AWS_ACCESS_KEY_ID -e AWS_SECRET_ACCESS_KEY \
  ghcr.io/urbanoova/urbanova-engine:sha-bf47420
```

- **Mode:** `live` by default. Mock is still there: `-e URBANOVA_SERVICE_MODE=mock`.
- **Probes:** liveness `GET /internal/health` (no key); readiness `GET /internal/ready` (with the key).
- **Stop timeout:** at least `URBANOVA_SHUTDOWN_GRACE_S` (120 s), so running jobs can finish.
- **It refuses to start** (exit 2, never printing the key) if the key is missing or shorter than 32 characters.
- **AI (optional):** set `URBANOVA_LLM_GROQ_API_KEY` (free tier) on the container. AI is used only when a call sends
  `ai_allowed: true`; otherwise the routes give the automatic answer.
- All settings with defaults: `docs/SERVICE.md` → "Settings".

### Step 3. Point the worker at it

| Rule | Value |
|---|---|
| Base URL | `http://<engine host>:8080/internal/v2/…` on the private network only |
| Headers | `X-Service-Key` on every call except health; send `X-Request-Id` and log it |
| `analyse` client timeout | 15 min (the engine stops itself at 840 s with 504 `deadline`) |
| Quick calls (extract, AI, report) | client timeout about 90 s (the engine stops at 60 s) |
| Retries | **only** 502, 503, 504 and network timeouts, **at most 2**; on 503 wait for `Retry-After` |
| Never retry | 400, 401, 409, 413, 415, 422 (the request itself is wrong, or the job is already running) |
| `output_prefix` | exactly `tenants/<tenant_id>/jobs/<job_id>` for `analyse`, and `…/report` for `report` |

The full error table: `docs/INTEGRATION_CONTRACT.md` Part A2.

### Step 4. Take the files

The engine writes every file to the bucket under `output_prefix` **before** it returns 200. For each entry in `files[]`:
1. read `output_prefix/path`;
2. check the size equals `bytes` and the SHA-256 equals `sha256`. If not, fail the ingestion (**don't** re-run the analysis) and log it;
3. use `media_type` for the content type;
4. copy it to your canonical key (`tenants/{tenantId}/projects/{projectId}/{kind}/{artifactId}.{ext}`) and keep the `path` → `artifactId` mapping;
5. after a successful ingestion, delete the workspace `tenants/{tenant_id}/jobs/{job_id}/`.

Keep a bucket lifecycle rule that deletes anything under `tenants/*/jobs/` older than 7 days. Details:
`BACKEND_ANSWERS_S20.md` §4.

### Step 5. Show these to users

- `partially_succeeded` with a module `unavailable` or `partial`: show its `reason` and warnings. It is not an error.
- `extract-rules` → `pages_not_read`: "not read" is **not** "no conditions". Show it.
- Thresholds marked provisional, and `approval_label`: show them as provisional.
- AI answers with `generated_by: fallback`: show the `label` and `fallback_reason`.
- Every dataset's `attribution` (the licences require it).

### Step 6. Remove the old path (ADR-003)

`WorkflowController`, `WorkflowEngineClient`, `AiEngine:BridgeKey` and `EmbeddedWorkflow`. The worker calls only this service.

### Step 7. The S20 checkpoint: mock and real give the same answers

Run your worker against the mock, then against `live`, with the requests in `examples/service/`. The bodies must match
except random ids (`fea_…`, `met_…`, `hs_…`), timestamps, `timings`, file sizes and hashes, and live data values.
Send us any other difference with its `request_id`.

### Step 8. Then B2–B4

A full job from the React app, through the worker and the engine, with the result and files saved in SQL Server and the
bucket. When it works, tell us the job id and we'll check the stored result together.

---

## 5. The service key

- **You generate it:** random, at least 32 characters.
- It travels only through the secret store or in person: **never in chat, a ticket or an email.**
- Rotation without downtime: set `URBANOVA_SERVICE_KEYS=old,new`, switch the worker, then set `new` (`docs/SERVICE.md` → "Rotating the key").

---

## 6. Decisions still open (CTO)

| Decision | What it affects for you |
|---|---|
| ADR-004: where files live | The bucket and provider for staging and production. S3-compatible storage is built and tested. |
| ADR-007: hosting | Where the container runs, the private network between the worker and the engine, retiring the old VM. |
| ADR-009: cloud AI for client documents | Whether `local_only` is the default per tenant. Keep sending `ai_allowed` and `local_only` per call. |

---

## 7. Known limits

- **Results are not validated on a real project yet.** NC-01 is a real plot with an invented design. Provisional thresholds stay provisional.
- **Run time** depends on the project and the host: 92–150 s for NC-01. A much larger project is covered by the time budget (§3).
- **Free-tier AI** has per-minute limits. Under load, AI routes fall back with a stated reason (`ai_quota`). That's by design.
- **The Arabic report wording** still awaits review by a native-speaking planner.

---

## 8. If something doesn't work

Send us the `request_id`, the route, the status code and `error.code` (and `details[].loc` for a 422).
**Never send the key, and no client data.** The container log has the same `request_id`.

---

## 9. Where everything is

| What | Where |
|---|---|
| The contract (routes, errors, retries, versioning) | `docs/INTEGRATION_CONTRACT.md` (Part A is the service) |
| A real request and response for every route | `examples/service/` |
| OpenAPI and JSON Schemas | `schemas/service_openapi.json`, `schemas/analysis_*.schema.json` |
| Running the container, all settings | `docs/SERVICE.md` |
| Our earlier answers (storage contract, decisions) | `docs/integration/BACKEND_ANSWERS_S20.md` |
| What was checked and how | `docs/VERIFICATION.md` (S20) |
| The end-to-end test and its results | `scripts/e2e_project.py`, `case_studies/new_cairo_nc01/CASE_STUDY.md` §7 |
| CI and the image | `.github/workflows/ci.yml`, `docker/Dockerfile`; the `e2e` workflow can be run from the Actions tab |
