# E1–E4 compatibility with the final S20 AI baseline

Status: **documentation and compatibility-test alignment only.** No production source, runtime
configuration, Worker, persistence, artifact, private client, public API or deployment change is
authorized or made by this record.

The final authoritative S20 AI baseline is pinned in `AI_S20_FINAL_BASELINE.md`. This document
does not repeat its hashes, fixture inventory or Python verification counts; it records only the
E1–E4 compatibility verdict and the boundary between proven compatibility and deferred production
work.

## Compatibility matrix

| Increment | Final S20 evidence | Verdict | Production change in this increment |
|---|---|---|---|
| E1 readiness | Final `ready.json` with eight checks, including the additive `filestore` check | Compatible: the response shape is unchanged and `checks` remains a free-form map | None |
| E2 Contract 2.0 | Final request/result schemas, OpenAPI snapshot and pinned analyse fixtures | Compatible: request schema and analyse fixtures are content-identical to the historical evidence; result-schema and OpenAPI drift is additive/documentation-only | None |
| E3 analyse transport | Live analyse at `df668dd` | Wire-compatible: request/response shapes, headers, correlation, `output_prefix`, strict JSON, size caps, file metadata, `Retry-After`, populated `timings.modules` and zero retries already work | None; failure taxonomy and timeout changes are deferred to PR-3 |
| E4 result normalization | Live analyse result with populated `timings.modules` | Compatible: E4 already accepts finite non-negative module timings and applies no `sum(modules) <= total_s` rule | None |

## E1 — readiness

At `df668dd` the readiness payload contains eight checks: `tesseract`, `config`, `shape_model`,
`output_dir`, `filestore`, `temp_disk`, `ai_providers` and `data_providers`. The additive
`filestore` check does not change the wire shape: `status` is still the upstream literal and
`checks` is still a name-to-check map, so no fixed check list exists in .NET.

Preserved and verified:

- readiness response shape unchanged; `checks` remains a free-form dictionary;
- the final `ready.json` parses through the real probe client with all eight checks;
- an additional readiness check does not break parsing;
- readiness `fail` still maps to HTTP 503 `not_ready`;
- `Retry-After: 30` is still preserved for `not_ready`;
- health remains unauthenticated and readiness still sends exactly one service key;
- E1 production code requires no modification.

## E2 — Contract 2.0

The historical E2 fixtures under `Fixtures/AiEngine/8d42852/Contract` are stored with CRLF in this
checkout. The final `df668dd` fixture family is pinned as LF-only bytes. After normalizing the
historical checkout's CRLF to the pinned LF form, the request schema and all five analyse fixtures
(sample-site request/response, NC-01 request/response and the negative request) are
content-identical. The final manifest's "byte-identical" wording therefore means the same
committed JSON blob, not the same checkout line endings.

Verified:

- the analyse request schema is wire-compatible with the historical baseline;
- sample-site and NC-01 analyse request/response fixtures are content-identical after line-ending
  normalization;
- the `analysis_result` schema change is documentation-only: only the `SearchReport.mode`
  description changed, with no field, type, enum or required-list change;
- the final OpenAPI documents all ten live routes and adds `pages_not_read`, the report
  request/`insights` members and the same `mode` description update;
- `ReportRequest.request` is required upstream and references `AnalysisRequest`;
- no .NET Report client exists yet, so the required upstream `request` member is not a break in an
  implemented .NET surface;
- Contract 2.0 remains the accepted and required version;
- the final and historical fixture sets remain separately pinned and independently testable;
- no E2 production model change is needed.

## E3 — live analyse transport

At `df668dd` live analyse is implemented. Historical statements that live work routes return 501,
or that `busy` and `deadline` are mock-only, describe `8d42852` only and are superseded by the
final baseline.

Already compatible with live analyse:

- final analyse request and response shapes;
- `X-Service-Key` and `X-Request-Id` behavior;
- `output_prefix`;
- strict JSON handling;
- response-size limits;
- no `X-Mock-Scenario` in production;
- `files` metadata;
- `Retry-After` parsing;
- real `timings.modules` parsing;
- zero retries inside E3.

Deferred to PR-3 (not implemented here):

- `BusyMockOnly` must become live `Busy`;
- `DeadlineMockOnly` must become live `Deadline`;
- explicit `JobRunning` mapping for HTTP 409;
- explicit `RateLimited` mapping for HTTP 429;
- explicit `BadGateway` or equivalent mapping for HTTP 502;
- the work-request timeout must support the 900-second Worker requirement;
- quick-call clients will require a timeout above the 60-second engine deadline;
- connection timeout must be separate from work timeout.

The current production enum member names and source XML comments still reflect `8d42852`; renaming
them and changing the taxonomy is a PR-3 production change. No E3 production behavior changes in
this increment.

## E4 — result normalization

At `df668dd` live analyse populates `timings.modules` from the engine. The pinned analyse response
fixtures are mock snapshots and still carry an empty `modules` map; that is a fixture property, not
an E4 limitation.

Verified:

- E4 already accepts finite non-negative module timings and preserves transport order;
- E4 does not require `sum(module timings) < total_s` because modules may run in parallel;
- `succeeded`, `partially_succeeded` and `failed` semantics remain compatible;
- `failed` inside HTTP 200 remains a terminal semantic result, not a transport failure;
- `input_fingerprint` remains engine-issued and is not recomputed by .NET;
- file candidates remain `path`, `media_type`, `bytes` and SHA-256 metadata only;
- `provider_requests`, `datasets` and additive nested recommendation/search evidence remain
  preserved where currently designed;
- E4 production code requires no modification for final S20 compatibility.

Job-state persistence and PartiallySucceeded domain/public mapping remain out of scope.

## All-route status at the final baseline

All ten routes are live upstream in the published image. "Integrated" below means the .NET side
already has a working private client for that route; it does not imply Worker execution,
persistence, artifact ingestion or a public route.

| Route | Upstream at `df668dd` | Integrated in .NET now | Later private client required |
|---|---|---|---|
| `GET /internal/health` | Live | Yes: E1 probe | No |
| `GET /internal/ready` | Live | Yes: E1 probe | No |
| `POST /internal/v2/analyse` | Live | Typed E3 private client exists; not Worker-wired and not publicly reachable | Worker wiring plus PR-3 taxonomy/timeout refresh |
| `POST /internal/v2/extract-plan` | Live | No | Yes |
| `POST /internal/v2/extract-rules` | Live | No | Yes |
| `POST /internal/v2/ai/insights` | Live | No | Yes |
| `POST /internal/v2/ai/ask` | Live | No | Yes |
| `POST /internal/v2/ai/chat` | Live | No | Yes |
| `POST /internal/v2/ai/what-if` | Live | No | Yes |
| `POST /internal/v2/report` | Live | No | Yes |

This increment adds no client, no public route and no public API.

## Focused evidence tests

- `AiEngineReadinessProbeTests.GetReadinessAsync_ParsesTheFinalS20FixtureIncludingTheAdditiveFilestoreCheck`
  — E1 final payload with eight checks.
- `AiS20FinalCompatibilityTests` — E2 final-versus-historical content identity, result-schema
  documentation-only drift, final OpenAPI routes and required `ReportRequest.request`, and
  Contract 2.0.
- `AiResultNormalizerTimingTests.FinalLiveShapedResponse_WithPopulatedModules_IsAcceptedAndPreserved`
  — E4 strict parse plus normalization of a populated `timings.modules` map.

## Boundary

No `backend/src/**`, migration, `appsettings*.json`, `docker-compose.yml`, `deploy/**`,
`frontend/**`, `.github/workflows/**`, public API contract, `AnalysisJob` Worker, E3 production
taxonomy, E3 timeout option, retry behavior, E4 normalizer, result persistence, artifact ingestion,
B5 storage, legacy Workflow path or either AI repository is changed. No Docker or live AI test is
run. Nothing is staged, committed, pushed or opened as a pull request.
