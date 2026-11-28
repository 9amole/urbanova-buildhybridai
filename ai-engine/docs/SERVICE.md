# Engine service runbook

This runbook covers running the service locally (mock or live mode) and as a container (S20 Steps 7+8). For the
contract itself, see [INTEGRATION_CONTRACT.md](INTEGRATION_CONTRACT.md) Part A.

## Run the service

```powershell
$env:URBANOVA_SERVICE_MODE = 'mock'; $env:URBANOVA_SERVICE_KEYS = '<a key of at least 32 characters>'; .\.venv\Scripts\python.exe -m urbanova.service
```

- **Mock or live:** `mock` answers every route from `examples/service/` after real request checks. `live` runs the engine on every route (since S20 Step 6).
- **Address:** the service listens on `http://localhost:8080`. `/internal/health` needs no key; every other route needs `X-Service-Key`.
- **When it refuses to start** (exit code 2, with a message that never contains key text):
  - the keys are missing or invalid;
  - the mode is unknown;
  - a configuration file is broken.
- **At startup** it logs the readiness result, with a warning for each check that is not `ok`.
- **Keys:** never put a key in a file in the repository or in chat. Share it through the secret store or in person.

## Run the container

The image is built, tested and published by CI ([`.github/workflows/ci.yml`](../.github/workflows/ci.yml)), from
[`docker/Dockerfile`](../docker/Dockerfile). Nobody builds it on a laptop.

```bash
docker run -d --name urbanova-engine -p 8080:8080 \
  --read-only --tmpfs /tmp -v urbanova-data:/var/lib/urbanova \
  --stop-timeout 130 \
  -e URBANOVA_SERVICE_KEYS="$URBANOVA_SERVICE_KEYS" \
  ghcr.io/urbanoova/urbanova-engine:sha-<commit>
```

- **Image and tags** (`ghcr.io/urbanoova/urbanova-engine`):
  - `:sha-<short commit>` for every push to `main`. Deploy this one, so you always know which commit runs.
  - `:main` points to the latest `main` build.
  - `:v<version>` is added for each release tag.
- **What's inside:** Python 3.11 (base image pinned by digest), the exact `requirements.txt` without pytest, Tesseract
  with Arabic and English, the `urbanova` package (config, model, fonts) and `examples/service/` (so mock mode works too).
- **User and folders:**
  - it runs as user `urbanova` (uid 10001); the code in `/app` belongs to root and can't be changed;
  - the only places it writes: `/tmp` (work folders and library caches) and `/var/lib/urbanova` (`URBANOVA_DATA_DIR`:
    the two caches, and the files when `URBANOVA_FILESTORE=local`). Mount a volume there to keep the caches between restarts;
  - so `--read-only` works, and is recommended.
- **Defaults set by the image:** `URBANOVA_SERVICE_MODE=live`, `URBANOVA_DATA_DIR=/var/lib/urbanova`,
  `URBANOVA_OUTPUT_ROOT=/tmp`. Everything else comes from the settings below, passed with `-e`.
- **Health check:** the image checks `/internal/health` every 30 s. Use `/internal/ready` (with the key) for the
  platform's readiness probe.
- **Stopping:** give the platform a stop timeout of at least `URBANOVA_SHUTDOWN_GRACE_S` (default 120 s) plus a few
  seconds, so running requests can finish (`--stop-timeout 130` above).
- **Clearing the caches:** delete the volume, or `docker exec urbanova-engine rm -rf /var/lib/urbanova/cache`.

### What CI checks on every pull request

- **tests:** the whole suite with Tesseract, offline, split into 3 parallel shards (`scripts/ci_shard.py`);
- **secret scan:** `scripts/secret_scan.py` over every tracked file (the same check as before every push);
- **contract guard:** a change under `schemas/` or `examples/service/` needs a change to `docs/INTEGRATION_CONTRACT.md`;
- **image:** build, run it read-only with a throwaway key, then `scripts/container_smoke.py` (health, readiness with
  Tesseract, an offline analysis, OCR of a scanned PDF, both reports, a wrong key refused), and a vulnerability scan
  that fails on critical issues that have a fix.

Pushes to `main` and `v*` tags then publish the image with the built-in `GITHUB_TOKEN` (no personal token).
To run the smoke test against any running service:

```powershell
$env:URBANOVA_SMOKE_KEY = '<the service key>'; .\.venv\Scripts\python.exe scripts\container_smoke.py --url http://127.0.0.1:8080
```

## Settings (environment variables)

| Variable | Meaning | Default |
|---|---|---|
| `URBANOVA_SERVICE_MODE` | `live` or `mock` | `live` |
| `URBANOVA_SERVICE_KEYS` | One key, or two separated by a comma during a rotation; each at least 32 characters | (required) |
| `URBANOVA_SERVICE_HOST`, `URBANOVA_SERVICE_PORT` | Address to listen on | `0.0.0.0`, `8080` |
| `URBANOVA_SERVICE_DOCS` | `on` serves the OpenAPI pages at `/internal/docs` | off |
| `URBANOVA_MAX_UPLOAD_MB`, `URBANOVA_MAX_JSON_MB` | Size limits for uploads and JSON bodies (413 above them) | 25, 10 |
| `URBANOVA_OUTPUT_ROOT` | Work folder for an analysis before its files are uploaded (removed after every call) | the system temp folder |
| `URBANOVA_SERVICE_MAX_ANALYSES` | Analyses running at once; more get 503 `busy` with `Retry-After: 30` | 2 |
| `URBANOVA_ANALYSE_DEADLINE_S` | Hard deadline of one analysis; then 504 `deadline` (the backend worker waits 15 min) | 840 |
| `URBANOVA_SERVICE_MAX_LIGHT` | Quick calls (extract, AI and report) running at once; more get 503 `busy` | 8 |
| `URBANOVA_LLM_PROVIDERS`, `URBANOVA_LLM_GROQ_API_KEY` (and the other `URBANOVA_LLM_*` keys) | AI models for the AI routes, free tier by default; keys only from the environment, never logged. Used only when a call sends `ai_allowed: true` | `groq,openrouter,ollama`, none |
| `URBANOVA_EXTRACT_OCR_S` | Time for reading scanned pages by OCR in one extract-rules call; later pages are reported as not read | 50 |
| `URBANOVA_EXTRACT_DEADLINE_S` | Hard deadline of one quick call (extract, AI, report); then 504 `deadline` | 60 |
| `URBANOVA_FILESTORE` | Where analysis files go: `local` or `s3` | `local` |
| `URBANOVA_FILESTORE_ROOT` | Folder of the local FileStore | `<data folder>/filestore` |
| `URBANOVA_S3_BUCKET`, `URBANOVA_S3_ENDPOINT`, `URBANOVA_S3_REGION` | S3-compatible bucket (`urbanova-staging`, `urbanova-prod`); the endpoint only for non-AWS stores | (for `s3`) |
| `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY` | Credentials of the S3 FileStore; the engine's may only write under `tenants/` | (for `s3`) |
| `URBANOVA_MIN_FREE_GB` | Free disk below this fails readiness; below twice this is degraded | 2 |
| `URBANOVA_SHUTDOWN_GRACE_S` | On stop, seconds running requests may finish | 120 |
| `URBANOVA_LOG_LEVEL` | `debug`, `info`, `warning` or `error` | `info` |
| `URBANOVA_LLM_CACHE`, `URBANOVA_LLM_CACHE_TTL_H` | AI answer cache on or off, and its lifetime in hours | `on`, 24 |

**Stopping:**
- **Within the grace time:** on a stop signal the service refuses new requests and lets running ones finish for up to `URBANOVA_SHUTDOWN_GRACE_S` seconds.
- **After it:** anything still running is stopped, and the backend worker's lease retries that job.
- **Container platform:** set its stop timeout to at least the grace time.

## How an analysis runs

1. **Checks:** the request is checked first (422 with field locations).
2. **Admission:** the job takes a slot (503 `busy` when all are in use) and its `job_id` (409 `job_running` if the same job is already running).
3. **The run:** the engine works in a temporary folder.
4. **Upload:** on success, every file is put in the FileStore under `output_prefix`, and the answer lists each file's size and sha256. The files are already in the store when the 200 arrives.
5. **The deadline:** after `URBANOVA_ANALYSE_DEADLINE_S` the answer is 504 `deadline` at once. The engine stops at the next module boundary, uploads nothing and removes its temporary folder. The job id is released immediately, so the worker's retry is accepted, while the slot stays taken until the stopped run has really ended.
6. **A caller that goes away:** the run stops the same way, and the call is logged with status 499.
7. **Clean-up:** the temporary folder is removed after every call. When an upload fails or a run is stopped, the files already uploaded under the prefix are deleted. A FileStore that cannot be written gives 503 `not_ready` (retryable).

## Reading a long scan (extract-rules)

- **Text-layer pages** are always read.
- **Scanned pages** are read by OCR until `URBANOVA_EXTRACT_OCR_S`, about 1.4 s per page on the 2009 Gazette scan, so about 35 pages in 50 s. Each later scanned page is listed in `pages_not_read`, and `warnings` names them in one sentence.
- **The answer is still 200,** with the candidates found on the pages that were read.
- **Show `pages_not_read` to the user:** "not read" is not "no conditions". A cut result is not cached, so a later call reads the document again from the start.

## Rotating the key

1. Set `URBANOVA_SERVICE_KEYS` to `old,new` and restart the engine. Both keys now work.
2. Switch the backend to the new key and deploy it.
3. Set `URBANOVA_SERVICE_KEYS` to `new` and restart the engine. The old key stops working.

## Readiness (`GET /internal/ready`)

Each check is `ok`, `degraded` or `fail`. The answer is 200 unless a check fails, then 503 `not_ready` with the failing
checks in `details`. None of the checks calls anything outside the process.

| Check | What it looks at |
|---|---|
| `tesseract` | Tesseract with Arabic and English data (`degraded` when missing: scanned pages cannot be read) |
| `config` | The configuration files load and the basis is complete (`fail` when broken) |
| `shape_model` | Switched off, or on and its file matches the sha256 in its card (`fail` otherwise) |
| `output_dir` | The work folder is writable (`fail` when not) |
| `filestore` | Local: its folder is writable. S3: the bucket and credentials are set, with no call made (`fail` otherwise) |
| `temp_disk` | Free disk space against `URBANOVA_MIN_FREE_GB` |
| `ai_providers` | At least one AI model configured (`degraded` when none: automatic answers only) |
| `data_providers` | The last outcome per data provider in this process (`degraded` after a failure in the past hour) |

## Logs

One JSON line per request on stdout:
- `time`, `request_id`, `method`, `route` (the route template, never a URL with a query);
- `status`, `duration_ms`, `job_id`, `tenant_id`, and `module_timings` (from S20 Step 4).

Request bodies, files, AI questions and answers, results and keys are never logged. An unexpected error also logs its
traceback, tagged with the same `request_id`; the caller only sees a generic message.

## What the engine keeps

The engine keeps only two caches under the data folder's `cache/`:
- **AI answers:** one folder per tenant (`cache/llm/t-<hash>/`). They expire after `URBANOVA_LLM_CACHE_TTL_H` hours (default 24) and are swept at startup and every hour. `URBANOVA_LLM_CACHE=off` switches the cache off.
- **Public provider data:** shared, each provider with its own lifetime (`cache_ttl_h` in `urbanova/config/providers.json`).

To clear either one, delete its folder; the engine rebuilds it on demand. Requests, results, uploads and questions are
not kept after a call ends.

## Check a request without running it

```powershell
.\.venv\Scripts\python.exe -m urbanova.engine validate examples\service\analyse.request.sample_site.json
```

It accepts a plain analysis request or a whole service envelope (then it checks the `request` inside). Exit 0 means
valid; exit 2 prints the field errors as JSON, with the same field locations the service returns (without the leading
`request`).
