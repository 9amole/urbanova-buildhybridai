# ADR-003: The backend's job worker calls the engine as a private internal service

**Status:** Accepted, 23 Nov 2026, by the CTO.

## Context

The backend already has a durable, idempotent job system (`POST /api/v1/analysis/run`, `AnalysisJob`, a claim and lease
worker) but no executor, so jobs stay `queued`. Today the app reaches the engine through a workflow gateway that logs in to
the engine as each user and, in places, embeds the engine's own web UI in an iframe.

The engine already exposes clean entry points with JSON Schemas: `analyse(request, output_dir)`,
`extract_plan(filename, bytes, site, epsg)`, `extract_rules(filename, bytes)`, plus the AI calls
(`docs/INTEGRATION_CONTRACT.md`, `schemas/`). An analysis can take minutes (the placement optimiser alone runs about 100 s).

## Decision

The engine runs as a private HTTP service on the internal network, reachable only by the backend's job worker, never by
the browser. It has five endpoints:

| Endpoint | Purpose |
|---|---|
| `POST /internal/v2/analyse` | Run an analysis: `{job_id, request: AnalysisRequest, output_prefix}` → `{result, files}` |
| `POST /internal/v2/extract-plan` | Read a drawing (GeoJSON, DXF, PDF, image) into features |
| `POST /internal/v2/extract-rules` | Read a planning document into rule candidates |
| `POST /internal/v2/ai/{insights, ask, chat, what-if}` | AI text from a stored result, checked by the engine |
| `GET /internal/health` | Version, `contract_version`, Tesseract and data-provider checks |

- **Authentication:** a service key in the `X-Service-Key` header, from a secret. There are no per-user engine accounts.
- **Calls:** the worker waits up to 15 minutes for an analysis and retries twice, only on 502, 503 or a timeout. The other
  endpoints answer within 60 s.
- **Shapes:** the request and result are the engine's JSON Schemas, versioned as contract 2.0. A minor version only adds
  fields, and the backend ignores fields it does not know.
- **Changes:** any change to a request or result shape starts as a pull request to the contract with an example,
  reviewed by both sides.

## Consequences

- **Engine (CTO):** builds the service, the container and contract 2.0 with example requests and results (E3–E5), first,
  because the backend depends on it.
- **Backend:** implements `IAnalysisPipelineClient` against these endpoints and the executor in `AnalysisJobWorker`
  (B2–B4). It keeps its strict parser, request fingerprint, idempotency and leases.
- **Removed:** `WorkflowController`, `WorkflowEngineClient`, `AiEngine:BridgeKey`, the iframe embed (`EmbeddedWorkflow`).
- **Checkpoint 1** is reached when a project created in the React app runs through this path and its result is saved in
  SQL Server.

## Options considered

- **The backend runs the engine's command line** (`python -m urbanova.engine analyse …`) in its own container: workable,
  but it couples the .NET image to Python, GDAL and Tesseract. Kept as a fallback.
- **A message queue between the backend and the engine:** more moving parts than one worker needs today; reconsider
  when several engine workers are needed.
- **Keep the gateway with per-user engine accounts:** rejected by ADR-002.
