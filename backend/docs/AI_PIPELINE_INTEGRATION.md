# AI Pipeline Integration (request/transport alignment + durable submission)

Status: **mapping and durable submission implemented; execution not implemented.**
`POST /api/v1/analysis/run` validates the public request, checks project ownership, builds the
exact Python `AnalysisRequestSchema` body, canonicalizes and hashes it, then atomically creates or
reuses one durable `queued` `AnalysisJob` and answers `202 Accepted` with status/result URLs. There
is no pipeline client implementation, worker, queue, lease, retry loop, cancellation, result
production or credential handling in this repository; every accepted job stays queued.

This document describes the internal bridge between the public Backend contract
(`BACKEND_API_SPEC.md` §1) and the Python runner contract. The public contract is **not** replaced
by the Python schema; differences are bridged explicitly and the remaining gaps are listed in
`AI_PIPELINE_OPEN_QUESTIONS.md`.

## Flow

```
HTTP POST /api/v1/analysis/run
  -> X-Project-Id header validation
  -> bounded strict JSON parse (4 MiB, depth 64)
  -> semantic validation + defaults -> PipelineAnalysisEffectiveRequest
  -> project existence / ownership gate
  -> PipelineAnalysisExecutionRequest (effective request + project id/name + AiPipeline options)
  -> PipelineRequestMapper.Map (pure, deterministic, no I/O)
  -> PythonAnalysisPipelineInvocation
       Request: exact AnalysisRequestSchema body
       IncludeSatellitePixels: derived from AiPipeline:Mode
       ClipToBoundary: public flag, stored separately (no Python member)
  -> canonical JSON + SHA-256 request hash
       (project id + canonical body + mode + clip; excludes user/job/time/retry/lease/paths)
  -> AnalysisJobSubmissionRequest
  -> create-or-reuse queued AnalysisJob (user + project + request hash)
       DB-enforced by the filtered unique active idempotency key
  -> 202 Accepted + Location: /api/v1/analysis/status/{job_id}
       body: job_id, status, status_url, result_url
```

The mapped invocation is persisted only as the canonical Python request body (`RequestJson`) plus
the separate mode/clip columns. Nothing is invoked, scheduled, leased, retried or advanced beyond
`queued`; a later execution PR owns that work. An identical submission from the same user for the
same project reuses the active job (202 again); a terminal job is never reused.

## Public to Python mapping

| Public request member | Python `AnalysisRequestSchema` member | Rule |
| --- | --- | --- |
| `site_geojson` | `boundary_geojson` | Copied verbatim as the validated `JsonElement` (Feature or single-Feature FeatureCollection). No merge, wrap or CRS transformation. |
| `grid_resolution_m` (default 30) | `config.cell_size_m` | Public range 10-1000 m inclusive. |
| `analysis_year` (default current UTC year) | `analysis_year` | Public range 2013-2030 inclusive. |
| `analysis_month` (default current UTC month) | `analysis_month` | 1-12 inclusive. |
| `clip_to_boundary` (default false) | *(no member)* | Carried as a non-serialized invocation hint. The current Python runner hardcodes `clip_to_boundary=False`. |
| `data_confidence_override` (null-only) | *(no member)* | Never forwarded; non-null values are rejected with `PIPELINE_REQUEST_CONFIDENCE_OVERRIDE_FORBIDDEN`. |
| *(no public member)* | `project_name` | Internal project label; currently `Project-{projectId:D}`. |
| *(no public member)* | `description` | Empty string (the Python default). No copy is invented. |
| *(no public member)* | `config.cloud_cover_max` | Server-owned `AiPipeline:CloudCoverMax`. |
| *(no public member)* | `config.hotspot_percentile` | Server-owned `AiPipeline:HotspotPercentile`. |
| *(no public member)* | `config.hotspot_min_tri` | Server-owned `AiPipeline:HotspotMinTri`. |
| *(no public member)* | `config.http_max_retries` | Server-owned `AiPipeline:HttpMaxRetries`. |
| *(no public member)* | `config.http_timeout_s` | Server-owned `AiPipeline:HttpTimeoutSeconds`. |
| *(no public member)* | runner argument `include_satellite_pixels` | `true` only for `AiPipeline:Mode=Satellite`; never a body member. |

`project_id`, `job_id`, output directories, credentials, TRI weights, circuit-breaker settings and
the public clip/confidence fields never appear in the Python body. The architecture guards assert
the exact DTO member sets.

## Server-owned options

Section `AiPipeline` in `appsettings.json`; bound with `IOptions<AiPipelineOptions>` and validated
at startup by `AiPipelineOptionsValidator` via `ValidateOnStart()`.

| Key | Default | Accepted values | Transport target |
| --- | --- | --- | --- |
| `Mode` | `Proxy` | `Proxy`, `Satellite` | separate `include_satellite_pixels` argument |
| `CloudCoverMax` | `20` | finite, 0-100 inclusive | `config.cloud_cover_max` |
| `HotspotPercentile` | `85` | finite, 50-99 inclusive | `config.hotspot_percentile` |
| `HotspotMinTri` | `0.50` | finite, 0-1 inclusive | `config.hotspot_min_tri` |
| `HttpMaxRetries` | `3` | integer, 0-10 inclusive | `config.http_max_retries` |
| `HttpTimeoutSeconds` | `30` | finite, greater than zero | `config.http_timeout_s` |

These values are deliberately **not** public request fields. A client cannot override
scientific controls, credentials or transport policy. `AiPipeline` contains no secret; credentials
for the future runner remain a deployment concern.

## Exact Python request body

The sanitized fixture
`backend/tests/Urbanova.UnitTests/Fixtures/Pipeline/pipeline-request.synthetic.proxy.json` is the
canonical sample. Its shape is:

```json
{
  "project_name": "Project-11111111-1111-1111-1111-111111111111",
  "boundary_geojson": {
    "type": "Feature",
    "properties": {
      "site_id": "SITE-SYNTH-001",
      "site_name": "Synthetic Site",
      "governorate": "Synthetic Governorate",
      "district": "Synthetic District"
    },
    "geometry": {
      "type": "Polygon",
      "coordinates": [
        [[31.00, 30.00], [31.01, 30.00], [31.01, 30.01], [31.00, 30.01], [31.00, 30.00]]
      ]
    }
  },
  "analysis_year": 2026,
  "analysis_month": 10,
  "description": "",
  "config": {
    "cell_size_m": 30,
    "cloud_cover_max": 20,
    "hotspot_percentile": 85,
    "hotspot_min_tri": 0.5,
    "http_max_retries": 3,
    "http_timeout_s": 30
  }
}
```

The fixture is synthetic and test-only; it is not real pipeline output or an AI/Data blessing.

## Security and data-handling rules

- No credentials, tokens, passwords, API keys, file paths, job ids, output locations or request
  hashes are present in any transport DTO or committed option.
- The mapper performs no logging. The request body, boundary geometry and project header are never
  logged by this path.
- The public request remains closed: unknown members are rejected, not captured or ignored.
- Startup validation prevents invalid server-owned values from producing an invalid transport
  request later.
- The persisted canonical request never contains credentials, file paths, output locations, job
  ids, the request hash, mode, clip or user identity; those live in separate columns where they
  belong, and the 202 body exposes none of them.
- Execution remains impossible by construction: no pipeline client implementation or DI
  registration exists, and the run action only persists a queued job. It cannot invoke, lease,
  retry, cancel or complete anything.

## Code map

| Concern | Type / file |
| --- | --- |
| Public submitted/effective models | `PipelineAnalysisRequest`, `PipelineAnalysisEffectiveRequest` |
| Scalar ranges | `PipelineRequestLimits`, `PipelineRequestValidator` |
| Internal execution context | `PipelineAnalysisExecutionRequest` |
| Pure mapper | `PipelineRequestMapper` |
| Python body DTOs | `PythonAnalysisPipelineRequest`, `PythonAnalysisPipelineConfig` |
| Invocation envelope | `PythonAnalysisPipelineInvocation` |
| Port | `IAnalysisPipelineClient` (no implementation) |
| Canonicalization + request hash | `AnalysisJobRequestHasher` |
| Submission contract | `AnalysisJobSubmissionRequest`, `AnalysisJobSubmissionResult`, `AnalysisJobSubmissionResponse` |
| Submission port / EF implementation | `IAnalysisJobSubmissionService`, `AnalysisJobSubmissionService` |
| Persistence | `AnalysisJob`, `AnalysisJobConfiguration`, `AddAnalysisJobSubmissionIdempotency` migration |
| Server-owned options | `AiPipelineOptions`, `AiPipelineOptionsValidator`, `Program.cs`, `appsettings.json` |
| Mapping/contract tests | `PipelineRequestMapperTests`, `AiPipelineOptionsTests`, `AnalysisJobSubmissionTests`, `ArchitectureGuardTests` |
| Sanitized fixture | `Fixtures/Pipeline/pipeline-request.synthetic.proxy.json` |

## What this increment deliberately does not do

No Pipeline execution, HTTP/process/container transport, queue or executor, no execution
retries/timeout enforcement/cancellation, no result parsing/production, no credential handling,
no file I/O, no generated zones or map endpoints, no frontend/auth changes, and no relaxation of
the public request or response contracts. A separate, disabled-by-default worker foundation
(URB-JOB-006) can claim and renew job leases but executes nothing; accepted jobs remain queued
under the default configuration.
