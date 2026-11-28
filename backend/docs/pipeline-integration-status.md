# Pipeline integration status (PR-1 foundation + PR-2 durable submission + URB-JOB-006 worker foundation)

Status of the AI/Data pipeline integration foundation (started on branch
`feat/ai-contract-foundation`). The approved **response** contract is schema `2.0` / pipeline
`4.0` (`backend/docs/BACKEND_API_SPEC.md`, commit `145ef10`). PR-1 implements the response
side: strongly typed Application contracts, strict JSON mapping, the semantic validator, a
transport-neutral invocation port, synthetic fixtures and unit/contract tests. The **request**
parsing/validation foundation was added separately, on `feature/pipeline-request-contract`, and
the **request/transport alignment** work described below was added on
`feature/ai-integration-contract-alignment`. PR-2 (branch
`feature/analysis-durable-submission`) adds durable submission and database-enforced idempotency.
URB-JOB-006 (`feature/analysis-worker-foundation`) adds a disabled-by-default claim/lease
coordinator. No increment introduces a concrete transport adapter, executor, retry loop, result
production or live Pipeline execution; accepted jobs remain `queued` unless an operator enables
the coordinator, which can only move them to `running`/leased.

## What exists now

- Response contract models: `_schema` + all nine documented domain objects
  (`Urbanova.Application.PipelineIntegration`), exact snake_case names via `[JsonPropertyName]`,
  explicit string enums, nullable sections so missing sections are semantic errors.
- Strict JSON mapping (`Urbanova.Infrastructure.Pipeline.PipelineResponseJson`): case-sensitive
  names, strict numbers, string-only enums, no comments/trailing commas, structured
  `PIPELINE_JSON_INVALID` failures.
- Semantic validator (`Urbanova.Application.PipelineIntegration.PipelineResponseValidator`):
  multi-error result with stable codes and dotted JSON paths. Only contract-supported rules are
  implemented (see below).
- Transport-neutral port: `IAnalysisPipelineClient` + typed
  `PythonAnalysisPipelineInvocation` (exact Python request body + separate
  `include_satellite_pixels` argument) + safe `PipelineInvocationResult`. **No implementation and
  no DI registration of a pipeline client anywhere in this repository.**
- Synthetic fixtures + README under `backend/tests/Urbanova.UnitTests/Fixtures/Pipeline/`
  (unit tests only; not real output; pending AI/Data blessing).

## Request contract foundation (added on `feature/pipeline-request-contract`)

The request side now has its parsing/validation foundation (BACKEND_API_SPEC.md §1). It is
deliberately **not** wired to anything: no endpoint, no DI registration, no persistence, no job
creation and no Pipeline invocation.

- Submitted model: `PipelineAnalysisRequest` captures each of the six documented members as a
  cloned `JsonElement` (`Urbanova.Application.PipelineIntegration`). This is a deliberate
  deviation from "nullable typed scalars": only the raw element distinguishes *absent* from
  *explicit null* and *wrong JSON type* from *out-of-range value* without throwing, and the
  closed contract carries no `JsonExtensionData` (unknown root members are rejected).
- Effective model: `PipelineAnalysisEffectiveRequest` with strongly typed values
  (`grid_resolution_m` double, `analysis_year`/`analysis_month` int, `clip_to_boundary` bool,
  reserved `data_confidence_override` string).
- Strict parser: `Urbanova.Infrastructure.Pipeline.PipelineRequestJson` (static; request-side
  counterpart of `PipelineResponseJson`). Case-sensitive names; comments, trailing commas,
  NaN/Infinity and duplicate members rejected; unknown root members rejected; 4 MiB UTF-8 cap;
  nesting depth 64; one `JsonDocument` parse with required members cloned, so no disposed
  document escapes.
- Validator: `PipelineRequestValidator` / `IPipelineRequestValidator` (Application) reports
  findings and never throws for client input; the effective request is materialized only when
  every field is valid.
- Limits: `PipelineRequestLimits` (4 MiB body, depth 64, 200,000 coordinate positions;
  operational property lengths 128/256/128/128). The approved AI/Data scalar ranges are also
  enforced here: `grid_resolution_m` is 10-1000 metres inclusive and `analysis_year` is
  2013-2030 inclusive. No site-area threshold, topology rule or CRS metadata shape is invented.
- Null/default semantics: `site_geojson` is required (absent and explicit null are invalid);
  `grid_resolution_m` (default 30), `analysis_year`/`analysis_month` (default: the supplied UTC
  instant's year and month) and `clip_to_boundary` (default false) default when absent or
  explicitly null; one `DateTimeOffset utcNow` argument drives both clock-derived defaults;
  `data_confidence_override` is null-only (every non-null value fails).
- GeoJSON structure: Feature or single-Feature FeatureCollection (empty/multi-Feature
  collections are rejected; no merge semantics), Polygon/MultiPolygon only, required
  `site_id`/`site_name`/`governorate`/`district` strings within the operational limits, WGS84
  longitude/latitude ranges, rings with at least four positions and exact numeric closure (no
  tolerance; extra position dimensions ignored). Any explicit `crs` member is rejected: no CRS
  metadata shape is approved, so coordinates must be WGS84 longitude/latitude. Topology,
  winding order, self-intersection, duplicate intermediate positions and site area are
  deliberately not checked.
- Findings are deterministic: stable codes, JSONPath-style paths (for example
  `$.site_geojson.geometry.coordinates[0][0][0]`), contract-order reporting (root fields, then
  GeoJSON traversal order) and safe messages that never contain raw values, geometry or parser
  internals. Coordinate traversal stops as soon as the position cap is exceeded.

### Request validation codes

| Code | Meaning |
| --- | --- |
| `PIPELINE_REQUEST_JSON_INVALID` | Payload is not valid strict JSON (malformed, comments, trailing commas, non-finite number literals). |
| `PIPELINE_REQUEST_TOO_LARGE` | UTF-8 payload exceeds the 4 MiB Backend operational limit. |
| `PIPELINE_REQUEST_TOO_COMPLEX` | Nesting depth (64) or coordinate-position count (200,000) exceeds the Backend operational limit. |
| `PIPELINE_REQUEST_ROOT_INVALID` | Payload root is not a JSON object. |
| `PIPELINE_REQUEST_UNKNOWN_FIELD` | Root member is not part of the closed contract. |
| `PIPELINE_REQUEST_DUPLICATE_FIELD` | Member name is duplicated in one JSON object. |
| `PIPELINE_REQUEST_FIELD_TYPE_INVALID` | Root field has the wrong JSON type (for example string instead of number). |
| `PIPELINE_REQUEST_SITE_GEOJSON_REQUIRED` | `site_geojson` is missing. |
| `PIPELINE_REQUEST_SITE_GEOJSON_INVALID` | `site_geojson` is not a supported Feature / single-Feature FeatureCollection. |
| `PIPELINE_REQUEST_FEATURE_COLLECTION_EMPTY` | FeatureCollection contains no Feature. |
| `PIPELINE_REQUEST_FEATURE_COLLECTION_MULTIPLE_UNSUPPORTED` | FeatureCollection contains more than one Feature. |
| `PIPELINE_REQUEST_SITE_PROPERTY_MISSING` | Required Feature property (`site_id`, `site_name`, `governorate`, `district`) is missing. |
| `PIPELINE_REQUEST_SITE_PROPERTY_INVALID` | Required property is not a non-empty string within its operational length limit. |
| `PIPELINE_REQUEST_UNSUPPORTED_GEOMETRY_TYPE` | Geometry type is not exactly `Polygon` or `MultiPolygon`. |
| `PIPELINE_REQUEST_UNSUPPORTED_CRS` | Explicit `crs` metadata is present. |
| `PIPELINE_REQUEST_COORDINATES_INVALID` | Coordinates are missing/null/empty or structurally incorrect (nesting, position shape, non-numeric ordinates). |
| `PIPELINE_REQUEST_COORDINATE_OUT_OF_RANGE` | Longitude/latitude is not finite or outside [-180, 180] / [-90, 90]. |
| `PIPELINE_REQUEST_RING_INVALID` | A linear ring is not an array, has fewer than four positions or is not exactly closed. |
| `PIPELINE_REQUEST_GRID_RESOLUTION_INVALID` | `grid_resolution_m` is not a finite number in the approved 10-1000 m inclusive range. |
| `PIPELINE_REQUEST_ANALYSIS_YEAR_INVALID` | `analysis_year` is not a plain integer in the approved 2013-2030 inclusive range. |
| `PIPELINE_REQUEST_ANALYSIS_MONTH_INVALID` | `analysis_month` is not an integer in 1-12. |
| `PIPELINE_REQUEST_CLIP_TO_BOUNDARY_INVALID` | `clip_to_boundary` is not a JSON boolean. |
| `PIPELINE_REQUEST_CONFIDENCE_OVERRIDE_FORBIDDEN` | `data_confidence_override` is non-null; the field is reserved and null-only. |

Now implemented: the public endpoints, the 4 MiB HTTP-level size enforcement, the read-side DI
registration, durable submission/idempotency and the opt-in job claim/lease coordinator (next
section). Still pending: live Pipeline invocation, an executor inside the worker, and result
production.

## Public request endpoints (durable submission added in PR-2)

The request contract is reachable over HTTP through the three public v1 analysis endpoints:

- `POST /api/v1/analysis/run` requires the `X-Project-Id` header, reads the body through the
  4 MiB HTTP bound (declared-length short-circuit, one byte past the limit, framework-413
  conversion), applies the single strict parse with the request-findings mapping (400/413/422),
  then the project existence/ownership gate (404/403). A valid request is mapped to the canonical
  Python `AnalysisRequestSchema` body, fingerprinted with a versioned SHA-256 request hash, and
  atomically created-or-reused as one durable `queued` `AnalysisJob`; the endpoint answers
  **202 Accepted** with `job_id`, `status`, `status_url`, `result_url` and a `Location` header.
  It never invokes a pipeline, reads/writes files, handles credentials, schedules work or
  advances the job. The run policy is a 10/min fixed window partitioned by the authenticated
  subject; every HTTP submission, including an idempotent replay, consumes one permit.
- Idempotency scope is `RequestedByUserId + ProjectId + RequestHash`. Only `queued`/`running`
  jobs are reused; `succeeded`/`failed` jobs are never reused. A filtered unique index on the
  persisted active key (`SHA-256(user + project + request hash)`, null once terminal) enforces
  this in SQL Server, so concurrent duplicate submissions converge on the database winner instead
  of creating two active jobs or returning a collision as 500.
- `GET /api/v1/analysis/status/{job_id}` projects the persisted job state (seven snake_case
  fields, no payload read; another owner's job is 403, a missing job 404).
- `GET /api/v1/analysis/result/{job_id}` answers `409 ANALYSIS_NOT_READY` for a queued/running
  job and `409 ANALYSIS_FAILED` for a failed job. A succeeded job is served only after the full
  verification gate (hash shape, strict UTF-8, byte-size equality, SHA-256 digest, strict schema
  2.0 parse, schema version, contract validation) and is re-serialized through the strict
  contract options as the response root.
- Every controlled failure on all three routes is `application/problem+json`; the framework 401
  challenge and 429 rejection are bodyless, and a malformed job id fails the `{job_id:guid}`
  route constraint with a bodyless framework 404.

DI registers the durable write port (`IAnalysisJobSubmissionService`), the read side
(`IAnalysisJobQueryService`, `IPipelineResponseValidator`) and — only when a connection string is
configured — the lease service and hosted worker. There is no Pipeline adapter, queue, executor,
retry loop or fake, and no Pipeline invocation happens anywhere.

## Worker claim/lease foundation (URB-JOB-006)

`AnalysisJobWorker` is a sealed `BackgroundService` that is **disabled by default**
(`AnalysisWorker:Enabled = false`); the disabled path returns before creating any DI scope or
touching the database. When enabled it:

- generates one random worker id per process (never logged), claims at most `BatchSize` jobs per
  cycle and renews only leases it still owns;
- never invokes a Pipeline, writes a result, produces generated zones, or advances a job to a
  terminal state — claimed jobs stay `running` until a future executor exists;
- on graceful shutdown releases every held lease with an independent ~5 s cancellation budget;
  release returns the job to `queued` and clears only the lease fields, preserving the attempt
  count and active idempotency key (the attempt count fences the old owner);
- logs safe diagnostics only and backs off for the poll interval after a failure instead of
  crashing the host or tight-looping.

The SQL Server lease service executes claim as one `UPDATE ... OUTPUT` over a `TOP (@batchSize)`
CTE ordered by `CreatedAt`, `Id`, using `UPDLOCK, READPAST, READCOMMITTEDLOCK, ROWLOCK` and
database UTC (`SYSUTCDATETIME`). This combination stays correct under read-committed snapshot
isolation (`READCOMMITTEDLOCK` forces locking reads), and `READPAST` lets competing workers skip
rows another claim is holding. Eligibility requires a non-null active idempotency key and either
`queued` or an expired/null-lease `running` row; legacy null-key rows and terminal jobs are never
claimed. Renew/release are single fenced updates on job id, `running`, active key, exact owner,
exact attempt count and a live lease, returning `false` rather than throwing when no row matches.
The additive `AddAnalysisJobLeaseFoundation` migration adds the four columns and
`IX_AnalysisJobs_WorkerClaim` while preserving `IX_AnalysisJobs_ActiveIdempotencyKey`.

Configuration defaults: `Enabled=false`, `PollIntervalSeconds=5`, `LeaseDurationSeconds=120`,
`BatchSize=10`; startup validation bounds each value and requires the lease to be at least three
times the poll interval.

## Internal request/transport alignment (added on `feature/ai-integration-contract-alignment`)

The run path maps the validated public request onto the Python runner's actual contract before
persisting the canonical job payload. The mapping is pure and produces no side effects:

- Effective request → `PipelineAnalysisExecutionRequest` (effective scientific request, project
  id/name and the server-owned options reference). The project name currently falls back to
  `Project-{projectId:D}` because the read-side query surface does not expose `Project.Name`.
- `PipelineRequestMapper` → `PythonAnalysisPipelineInvocation`, containing the exact
  `AnalysisRequestSchema` body (`project_name`, `boundary_geojson`, `analysis_year`,
  `analysis_month`, `description`, nested `config`) and the separate mode-derived
  `include_satellite_pixels` argument. `description` is the Python default (empty string); the
  public request has no description member and none is invented.
- `AiPipeline` options (`Mode`, `CloudCoverMax`, `HotspotPercentile`, `HotspotMinTri`,
  `HttpMaxRetries`, `HttpTimeoutSeconds`) are server-owned, bound from configuration and validated
  at startup. Clients cannot submit `config`, credentials or any of these values.
- Deliberate non-mappings are documented in `AI_PIPELINE_INTEGRATION.md`: `clip_to_boundary` is
  carried only as a non-serialized envelope hint because the current Python runner hardcodes
  `False`; `data_confidence_override` is null-only and not forwarded. `include_satellite_pixels`
  is never part of the body.
- The mapped invocation is **not sent anywhere**. Its request body is canonicalized (compact,
  ordinal key sort, normalized numbers, array order preserved) and stored as `RequestJson`; the
  mode and public clip flag are stored in separate columns; the request hash covers project id,
  canonical payload, mode and clip but excludes the user, job id, timestamps, retries, lease,
  output paths and credentials. No transport, executor, Pipeline execution or result production
  exists; the separate disabled-by-default worker only coordinates leases.

Deferred scientific questions (site-area threshold, CRS shape, topology/winding/site-area checks)
remain explicitly unmodeled and never inferred.

## Forward-compatibility policy (explicit)

- Known fields are strongly typed and validated; a missing known field stays missing (never
  defaulted to zero/empty) and is reported as `PIPELINE_FIELD_REQUIRED`.
- Unknown additive members are tolerated and captured via `JsonExtensionData` at the root,
  section, zone-entry and analysis-variable-entry levels. They never influence known-field
  validation. Documented and covered by fixtures + tests.
- Unknown enum names and numeric enum values are hard parse failures (`PIPELINE_JSON_INVALID`);
  values are never silently mapped to a default.

## Stable validation error codes

| Code | Meaning |
| --- | --- |
| `PIPELINE_JSON_INVALID` | Payload is not parseable as schema 2.0 (malformed JSON, wrong known-field type, unknown enum). |
| `PIPELINE_SCHEMA_VERSION_UNSUPPORTED` | `_schema.version` missing or not in the supported list (currently `2.0`). |
| `PIPELINE_SECTION_MISSING` | `_schema` or one of the nine domain objects is absent. |
| `PIPELINE_FIELD_REQUIRED` | Required field missing/null/blank. |
| `PIPELINE_FIELD_INVALID` | Present value invalid for its documented domain (non-UTC timestamp, currency ≠ EGP, ...). |
| `PIPELINE_VALUE_OUT_OF_RANGE` | Numeric value outside its documented range or not finite. |
| `PIPELINE_ORDER_INVALID` | Individually valid values inconsistent with each other (min > max, available > total, band ordering, ...). |
| `PIPELINE_DUPLICATE_VALUE` | Identifier expected unique appears twice (zone_id, cluster_id, cluster_rank, intervention rank, scenario + horizon). |
| `PIPELINE_UNKNOWN_REFERENCE` | A referenced zone or cluster id does not resolve. |
| `PIPELINE_TOTAL_MISMATCH` | Counts/amounts do not reconcile with a documented total. |
| `PIPELINE_PERCENTAGE_MISMATCH` | A percentage group does not sum to approximately 100. |
| `PIPELINE_RATIO_INVALID` | An ROI ratio is inconsistent (missing/zero denominator or not reconcilable). |

Paths follow `section.sub.field[index]` (e.g. `thermal_risk.zone_scores[2].tri_score`); `$`
denotes the payload root.

## Centralized tolerances (named, justified)

| Tolerance | Value | Rationale |
| --- | --- | --- |
| `PercentageTotal` | 1.0 pp | Groups of 3–6 rows printed at 0.1 pp precision accumulate ≈0.05 pp per row of rounding; a real miscomputed group still fails. |
| `MonetaryAbsoluteEgp` | 1.0 EGP | Totals are integer EGP in the contract; absorbs float/format noise only. |
| `MonetaryDerivedRelative` | 0.1 % | Derived money values (per-row products, ROI ratios) print with limited precision. See the ROI note below. |
| `AreaConversionHa` | 0.01 ha | `area_ha` is printed at 2-decimals; 0.01 ha (100 m²) absorbs the m²→ha rounding. |
| `TriValue` | 1e-6 | Float tolerance at the TRI [0, 1] boundaries and weight comparisons. |
| `WeightTotal` | 0.01 | Documented TRI weights are constants summing to 1.0; 1 pp absorbs rounding, more fails. |

## Implemented vs. deliberately deferred rules

Implemented (contract-supported only): section presence; schema version; UTC timestamp; weight
completeness/range/sum; weight equality between `_schema.tri_active_weights` and
`thermal_risk.formula.weights`; site identity non-emptiness; coordinate/bbox ranges and bbox
ordering; positive areas/perimeter/grid resolution; `area_ha` ≈ `area_m2`/10,000;
analysis-variable stats ordering and `available ≤ total`, `coverage_pct ∈ [0,100]`; TRI value
domains; threshold band ranges and ordering; classification counts/percentages reconciliation
against `total_zones`; zone_scores count, non-empty unique `zone_id`, percentile range, cause
enum; duplicate zone refs rejected; cause distribution sums; six-factor mean attribution sum;
zone/cluster reference resolution; cluster id/rank uniqueness; recommendation priority sums and
`immediate + planned + preventive == zones_with_interventions`; intervention id/name
non-emptiness, unique per-zone ranks, non-negative costs; per-zone/intervention cost
reconciliation; budget percentage sum; ROI denominators and ratio reconciliation; scenario
uniqueness and hotspot-count upper bounds.

Deferred on purpose (pending AI/Data — **not** implemented, never inferred):

- Threshold inclusivity/exclusivity at **0.35 / 0.60** and any priority-band derivation rule.
  Boundary values are neither rejected nor reclassified (covered by the boundary fixture test).
- `zone_id` format/stability rules and tie-break ordering; validation is limited to non-emptiness,
  uniqueness, reference resolution and reconciliation. Array position is never treated as
  identity. No `PolygonIndex`/geometry mapping is created or inferred.
- `tri_percentile` definition, UTCI derivation, full disclaimer texts, and the full intervention
  catalog (only non-emptiness of ids/names is checked).
- Expected-impact delta formulas (`mean_delta_tri_abs` sign convention vs `tri_points_reduced`):
  values are range/finiteness-checked only; no formula is assumed.
- Climate scenario row count (the contract shows four rows but does not normatively fix it);
  duplicates of `scenario + horizon_year` are rejected.
- `DESC` ordering of `zone_scores` (tie-breaks unspecified) and class↔score consistency
  (boundaries pending).
- Distribution total reconciliation only when the payload contains a complete 10-bin sample —
  the contract's own example shows a partial sample ("10 bins total" note).

## Known contract-sample inconsistencies (carried verbatim, not normalized)

- **ROI rounding**: the contract example's `cost_per_tri_point_egp` (1,816,895) differs from
  `total_cost_egp / |tri_points_reduced|` (1,816,502.46) by ≈0.022 %. `MonetaryDerivedRelative`
  (0.1 %) accepts this documented rounding; the pipeline output is not rewritten.
- **`data_confidence` vs coverage**: the contract example labels confidence `LOW` while variable
  coverage is 92.5–94.9 %. Confidence is carried and validated as an enum value only; no
  re-derivation from coverage occurs.
- The contract sample uses JSONC comments and ellipses; real payloads and our fixtures are
  strict JSON (comments/ellipses are parse failures by design).

## Invalid-response behavior (future intent, not implemented here)

When an invocation eventually exists and validation fails, the intended behavior is: the
analysis **job fails**, **no projection/snapshot is created**, only a safe internal error is
surfaced (stable code + path, no raw payload, no stack traces), and the raw payload may be kept
for diagnostics. Raw-retention policy and retryability classification are **pending AI/Data**
and are deliberately not modeled.

## Pending decisions blocking later PRs

- **Final request contract** (site_geojson, grid_resolution_m, analysis_year/month,
  clip_to_boundary, ...): the public contract, internal Python mapping, canonical persistence and
  idempotent submission now exist; execution/invocation remain unimplemented, so every accepted
  job stays queued. The mapping and remaining contract gaps are tracked in
  `AI_PIPELINE_INTEGRATION.md` and `AI_PIPELINE_OPEN_QUESTIONS.md`.
- **Invocation transport** (HTTP service vs. process vs. container), credentials, deployment,
  error taxonomy and retry enforcement: no runnable pipeline client exists in this repository.
  `HttpMaxRetries` and `HttpTimeoutSeconds` are validated configuration values only; no retry loop
  or HTTP client is registered.
- **Zone identity/geometry additions** (per-zone geometry/centroid + CRS, format/stability,
  artifact size limits) for the backend-owned generated-zone artifact.
- **Fixture blessing**: all fixtures are synthetic and await AI/Data review (see the fixtures
  README).

## Out of scope for PR-1, PR-2 and URB-JOB-006

PR-1 introduced no worker, adapter, persistence or live Pipeline execution. PR-2 adds only the
durable queued-job submission and its idempotency. URB-JOB-006 adds only the opt-in claim/lease
coordinator and its schema. Together they deliberately exclude concrete transports and
pipeline-client DI registrations, Pipeline execution, retries/timeout enforcement for execution,
credential handling, result parsing/production, job terminal transitions from the worker,
generated zones, map endpoints, frontend changes and fake production results.
