# AI Pipeline Integration - Open Questions

These are the unresolved request/transport questions after the PR1 alignment and PR2 durable
submission. None blocks durable submission: a valid, owned request is persisted as a `queued` job
and answers 202. They must be resolved before a worker, transport adapter or execution loop is
added; no accepted job is executed today.

| # | Question | Current behavior | Impact if unresolved | Likely owner |
| --- | --- | --- | --- | --- |
| 1 | What is the canonical value for Python `project_name`? | Backend sends `Project-{projectId:D}` because the read-side query surface does not expose `Project.Name`. | Python's result envelope uses this value as `project_id`; operators would see a synthetic label instead of the real project name. Extending the query surface is a separate interface change. | Backend + AI/Data |
| 2 | Can the runner honor `clip_to_boundary=True`? | The public flag is validated and carried on the invocation envelope, but the Python body has no member and the runner hardcodes `False`. | A public `true` value cannot take effect. The Backend must not claim clipping works until the runner accepts it (or the public contract is narrowed). | AI/Data |
| 3 | Should `hotspot_percentile` and `hotspot_min_tri` come from request `config` or runner environment settings? | Backend sends the validated `AiPipeline` values in `config`; the current runner ignores them and reads `get_settings()`. | Server-owned hotspot tuning appears effective but is not. Either the runner must consume `request.config`, or the Backend must stop sending values it cannot enforce. | AI/Data |
| 4 | Should `include_satellite_pixels` become an `AnalysisRequestSchema` member? | Backend derives it from `AiPipeline:Mode` and carries it as a separate runner argument. It is never serialized into the body. | A future transport adapter must pass both the body and the argument; a body-only integration would lose the mode. | AI/Data + Backend |
| 5 | What should the `analysis_year` default do after 2030? | Default remains the current UTC year; the validator accepts only 2013-2030. The default is not clamped or rejected against the range. | After 2030, a request omitting the year could materialize an out-of-range value. Options: clamp (invents a year), fail explicitly, or extend the supported window. | AI/Data + Product |
| 6 | Which grid range is authoritative: the Python `cell_size_m > 0` schema or the handoff's 10-1000 m? | Backend enforces 10-1000 m inclusive and documents the tightening. | If the runner truly supports smaller or larger cells, the Backend rejects valid requests. If it does not, the Python schema is too permissive. | AI/Data |
| 7 | What should `description` contain? | Backend sends the Python default empty string. The public request has no description member and no copy is invented. | If AI/Data requires a meaningful description, the Backend needs an approved source (for example a canonical project description field). | Product + AI/Data |
| 8 | What is the transport: HTTP service, Python subprocess, container or queue worker? | No transport or client implementation exists; accepted jobs stay `queued` and nothing consumes the persisted canonical request. | Determines authentication, process lifecycle, output collection, cancellation and deployment topology. | Architecture + AI/Data |
| 9 | Who owns pipeline credentials and how are they injected? | No credentials exist in `AiPipeline`, DTOs or fixtures. | Satellite mode cannot run without Earthdata/Copernicus credentials. They must not travel through the public request or committed configuration. | AI/Data + Security |
| 10 | How are Backend job/project identity and Python output files correlated? | The canonical request is persisted without a job id or output directory, and the runner contract accepts them as separate arguments. | A worker needs an approved identity/output convention before execution, result persistence or polling can be added. | Backend + AI/Data |
| 11 | What is the retry/error taxonomy and who enforces `HttpMaxRetries`/`HttpTimeoutSeconds`? | Options are validated but unused; no HTTP client or retry loop exists. | Timeout/retry behavior is currently undefined at runtime. | AI/Data + Backend |
| 12 | Is an explicit GeoJSON `crs` member acceptable? | Public validator rejects every explicit `crs` member; the AI fixture includes a `urn:ogc:def:crs:OGC:1.3:CRS84` member. | A caller copying the AI fixture would receive 422 `PIPELINE_REQUEST_UNSUPPORTED_CRS`. Either the fixture should omit CRS or an approved shape must be defined. | AI/Data + Backend |
| 13 | Should `data_confidence_override` ever be enabled? | Null-only; every non-null value is rejected. | No override can be requested today; enabling it needs authorization and scientific semantics. | Product + AI/Data |

## Non-questions (settled by this PR)

- The public request stays the closed six-member contract; the Python schema does not replace it.
- Unknown members are rejected, never ignored.
- Server-owned scientific controls and retry/timeout values are not public request fields.
- No credentials, paths, job/output fields or `include_satellite_pixels` appear in the Python body.
- A valid owned request persists one canonical `queued` job and answers 202 with status/result
  URLs; the endpoint never invokes a pipeline. Idempotent replays reuse only `queued`/`running`
  jobs, and every accepted job remains queued under the default (worker-disabled) configuration
  until an execution increment exists.
