# E2: AI Contract 2.0 compatibility and evidence increment

Status: **implemented, tested, no commit/push** (owner decides when to merge).
Pinned AI evidence baseline: `https://github.com/Urbanoova/urbanova-1.1` @ **8d428521c5ef418e8e7f5d7bf8880efc2b057dd3** (full SHA; verified at copy time 2026-11-25).

**Final S20 baseline addendum (2026-11-28):** the final authoritative S20 baseline is
`df668ddfa1939705890c342ddf5a281d05b495d7`, published as
`ghcr.io/urbanoova/urbanova-engine:sha-bf47420` (image source
`bf474200f9f8937629e0c0698f4c877fb82b258a`). The `8d42852` fixture set and the tests described in
this document are unchanged and remain independently tested; the final set is pinned separately
under `Fixtures/AiEngine/df668dd/` and documented in `AI_S20_FINAL_BASELINE.md`. Drift since
`8d42852` is additive only (extract-rules `pages_not_read`, report request `request`/`insights`,
`SearchReport.mode` description); the analyse request/response fixtures and the request schema are
byte-identical as committed blobs (the historical checkout stores them with CRLF).

> **Final S20 E1–E4 compatibility refresh (2026-11-28):** the final `df668dd` fixture family is
> LF-only, while the historical E2 fixtures in this checkout are stored with CRLF. After normalizing
> the historical checkout's CRLF to the pinned LF form, the request schema and all five analyse
> fixtures are content-identical; "byte-identical" in the final manifest means the same committed
> JSON blob, not the same checkout line endings. The `analysis_result` change is documentation-only
> for the `SearchReport.mode` description, and the OpenAPI additions are `pages_not_read`, report
> `request`/`insights` and the same `mode` wording. `ReportRequest.request` is required upstream; no
> .NET Report client exists yet, so this is not a break in an implemented .NET surface. Contract 2.0
> remains final, the final and historical fixture sets remain independently testable, and no E2
> production model change is needed. See `AI_S20_E1_E4_COMPATIBILITY.md`.

## 1. Source-of-truth precedence (applied)

For implemented private AI Engine contracts the precedence is (S1–S5, in order):

1. **Executable Python models, service code and tests** at 8d42852 — e.g.
   `urbanova/engine/contract.py` (`AnalysisRequest`, `AnalysisResult`),
   `urbanova/service/models.py` (`AnalyseRequest`, `AnalyseResponse`),
   `urbanova/service/app.py` (the service routes), `urbanova/api.py`.
2. **Committed JSON schemas** — `schemas/analysis_request.schema.json`,
   `schemas/analysis_result.schema.json`, `schemas/service_openapi.json` (pinned copies under
   `Fixtures/AiEngine/8d42852/Contract/schemas/`).
3. **Committed `examples/service`** — the approved analyse fixtures are pinned (§4).
4. **Integration documentation.**

When sources disagree, E2 recorded conflicts in this document and followed executable behavior for
currently implemented behavior; the public .NET contracts were preserved, not silently changed.

**.NET remains authoritative for:** public APIs, authorization, `AnalysisJob`s, persistence, audit,
orchestration, B5 artifact storage (§11).

## 2. Upstream files adopted (pinned)

| File | Copied from (AI repo path) | Source SHA-256 | Byte length |
|---|---|---|---|
| `schemas/analysis_request.schema.json` | `schemas/analysis_request.schema.json` | `B172B295A231592DAAA1682AF9D54ACC523229BEC06241285A65C1DD23AA3E49` | 20394 |
| `schemas/analysis_result.schema.json` | `schemas/analysis_result.schema.json` | `A3CF21C4CA1C73A55B764D3266F31DA8D25864123CBF5F82B4B7400B8E580828` | 38067 |
| `schemas/service_openapi.json` | `schemas/service_openapi.json` | `26759D3E67A42C22BE4E6F820C11383DB700309C6FB2C7AC4030B752ACA23A01` | 136368 |
| `examples/service/analyse.request.sample_site.json` | same path in AI repo | `892618AD3138DEA6D55734660BBC4B07DABA305B97C6C69F59A5CD01EDCF54ED` | 31967 |
| `examples/service/analyse.response.sample_site.json` | same path | `DFC520B758F9F998769A33C235BCED4A020ABCE425A9513B5BCD6F067814493C` | 875952 |
| `examples/service/analyse.request.nc01.json` | same path | `76B19B949B7F9A5699A54F03C8FB864C1C0090E28215C7DB8D644F5474A5084F` | 169482 |
| `examples/service/analyse.response.nc01.json` | same path | `873BA86DE0E584FC48CC2DF11FD414FE2451B4ED3452DAC0FC9D3F30A4180863` | 3129919 |
| `examples/service/analyse.request.invalid.json` | same path | `FD588D76E6E9CC71F8BA37C77466082A33EC795D5F1FE66D4EF2A44A200F3C7B` | 31009 |

Destination hashes were asserted equal at copy time; `AiContractFixtureIntegrityTests` re-verifies
them on every run (§9). Filenames verified against `git ls-files` at the pinned SHA: **no
discrepancies**.

All other `examples/service` files (`ai_ask.*`, `ai_chat.*`, `ai_insights.*`, `ai_what_if.*`,
`report.*`, `extract_plan.*`, `extract_rules.*`, `error.*`, `health.json`, `ready.json`) were
reviewed and are **out of the E2 adoption set** (their routes are not in the E2 boundary, see §11).

## 3. Fixture manifest

`Fixtures/AiEngine/8d42852/Contract/manifest.json` (`schema: urbanova.ai-contract-fixtures/v1`)
pins the AI SHA, the eight files above with their source paths, SHA-256, byte lengths, verification
date, purpose, and kind (positive/negative). The manifest is data; the integrity tests
(`AiContractFixtureIntegrityTests`) assert:

- the manifest pins the full AI SHA;
- destination hashes equal manifest hashes (self-contained CI);
- no fixture path resolves outside the pinned directory;
- the directory is a closed set (manifest + README + the eight files).

## 4. Compat analysis — public .NET request (`PipelineAnalysisRequest`) vs AI Contract 2.0

Comparison performed by `AiContractRequestCompatibilityTests` (field-by-field; required/optional
fields, JSON property names, enums, ranges, limits, unknown-field and duplicate-field rules,
NaN/Infinity, size/depth limits; see §12).

**Verified mismatch (public contract preserved):** the public request (E1) has no version,
`site`, `objectives`, `designs`, `rules`, `rates`, `settings` or `compare` members at all — it is
the six-field E1 shape: `site_geojson` (required), `grid_resolution_m`, `analysis_year`,
`analysis_month`, `clip_to_boundary`, `data_confidence_override` (null-only). The AI 2.0 request
requires `contract_version` + `site` and carries the design/rule/rate/settings/compare model the
E1 public contract does not have. Public members: `site_geojson`, `grid_resolution_m` (10–1000 m),
`analysis_year` (2013–2030), `analysis_month` (1–12), `clip_to_boundary`, `data_confidence_override`.
Intersection of public and AI root members: **empty**.

**Boundary:** AI Contract 2.0 is the *private transport* for the engine (`AnalyseRequest` envelope
in `urbanova/service/models.py`, verified in `AiContractRequestCompatibilityTests`). The public
Backend request is a different, older contract. `PipelineRequestMapper` still maps the E1 public
request to the E1 Python runner request (`PythonAnalysisPipelineRequest`, six members:
`project_name`, `boundary_geojson`, `analysis_year`, `analysis_month`, `description`, `config`).
No new public request type was created; `AiContractArchitectureTests` proves no AI-named type is
public in the API assembly.

**Verified agreement points (no fix needed):** all enum sets asserted by `AiContractRequestCompatibilityTests`
match both the pinned Python models (`urbanova/engine/contract.py`) and the pinned AI schema:
objectives, design kinds, rule types, quantity types, settings modules; numeric ranges on site
coordinates (±90/±180), `grid_resolution_m` 10–1000, `analysis_year` 2013–2030, rate min 0,
currency 3 chars; design cap 6; `Design.id` pattern `^[A-Za-z0-9_.:-]+$`.

**Public limits preserved** (pinned by `AiContractRequestCompatibilityTests`): `MaxRequestBodyBytes`
4 MiB, `MaxJsonDepth` 64, `MaxCoordinatePositions` 200,000 (E1 transport robustness limits).

## 5. Private transport comparison (`PythonAnalysisPipelineRequest` vs AI Contract 2.0 request)

**Verified mismatch:** the E1 private runner request is the 6-member body above (`project_name`,
`boundary_geojson`, `analysis_year`, `analysis_month`, `description`, `config`); the implemented
AI 2.0 private transport is the `AnalyseRequest` envelope (`job_id`, `tenant_id`, `output_prefix`,
`request` where `request` is `AnalysisRequest`, verified in §4). They are different models of
different eras; E2 records the mismatch here and leaves the E1 mapper untouched.

**Decision (documented, no code change):** a future AI-2.0 mapping belongs to the future adapter
that E2 explicitly excludes (§11). No mapping tests are added because no mapping changed.

## 6. Result contract comparison

`PipelineAnalysisResponse` (public, schema 2.0/pipeline 4.0) vs the AI result schema and the
upstream sample-site response fixture (verified by `AiContractResponseCompatibilityTests`):

- Public root: `_schema`, `site_profile`, `analysis_results`, `thermal_risk`, `problem_areas`,
  `cause_attribution`, `recommendations`, `expected_impact`, `cost_estimate`, `future_predictions`;
  `JsonExtensionData` keeps unknown additive members (existing forward-compat behavior).
- AI result required: `contract_version`, `engine_version`, `analysis_version`, `request_id`,
  `input_fingerprint`, `generated_at`, `usage_context` (enum `non_commercial_evaluation`,
  `commercial`), `status` (enum `succeeded`, `partially_succeeded`, `failed`), `designs`, `datasets`,
  `provider_requests`, `comparison`, `warnings`, `limitations`.
- Verified: the sample-site response fixture (`analyse.response.sample_site.json`) contains all
  14 AI result keys plus `job_id`/`contract_version` envelope fields; `Hotspot.number` is integer
  per schema and present as numbers in fixture hotspots.
- Verified mismatch: the public contract has no equivalent of the AI `job_id`/`tenant_id`/
  `output_prefix` envelope and of AI result fields with different names (e.g. `status` in AI is
  `succeeded|partially_succeeded|failed`; public uses the same strings). E2 keeps the public
  response as the Backend-facing contract.

## 7. Versioning verdict

- AI request schema accepts `1.0`, `1.1`, `1.2`, `1.3`, `2.0`; `2.0` is recognized (`AiContractVersionTests`).
- Python `CONTRACT_VERSION = "2.0"`; `ACCEPTED_REQUEST_VERSIONS` equals the schema enum
  (pinned constants in `AiContractVersionTests`).
- Unsupported versions (`0.9`, `3.0`, `2.00`, `1.4`, `v2.0`, `""`, `latest`) are rejected — the
  schema enum is closed and `PipelineRequestJson` rejects unknown root members (fail closed).
- .NET supported-version rule (existing, preserved): `PipelineResponseValidator.SupportedSchemaVersions
  == ["2.0"]` (pinned by `AiContractVersionTests`).
- Integer enums fail closed: AI result `Hotspot.number`, `Hotspot.merged_from` are `integer`
  (pinned); the public response deserializer already rejects unknown enum values
  (`JsonStringEnumConverter(allowIntegerValues: false)`).

## 8. Validation verdict

Verified via `AiContractRequestCompatibilityTests` and the existing parser tests:

- **Required fields** — AI request: `contract_version`, `site` (schema required list).
- **Optional fields** — everything else carries a default or is nullable in the Python model.
- **Exact JSON property names** — asserted against the AI schema root for request, and against
  the public response roots for both contracts.
- **Enums/ranges** — see §4 and §5.
- **Collection limits** — designs `maxItems` 6; compare alternatives min 1 / max 5;
  `Rules.Verified` max one per rule type; settings module list fixed enum.
- **Unknown-field rules** — AI request schema is closed (`additionalProperties: false` at root);
  .NET public request is closed (`PipelineRequestJson` rejects unknown root members); the public
  response tolerates additive members (`JsonExtensionData`).
- **Duplicate-field behavior** — `PipelineRequestJson` rejects duplicates case-sensitively
  (`PIPELINE_REQUEST_DUPLICATE_FIELD`); pinned by `AiContractRequestCompatibilityTests`.
- **NaN/Infinity rejection** — `PipelineRequestJson` rejects `NaN`, `Infinity`, `-Infinity`
  (strict scan), pinned by tests.
- **Body size and depth limits** — 4 MiB / depth 64 (public), pinned by tests.

## 9. Baseline-integrity tests (AI repo)

`AiContractFixtureIntegrityTests` (8 theory groups + 1):

- manifest pins the full AI SHA;
- destination hashes equal manifest hashes;
- every manifest entry has sourceRepoUrl/sourcePath/sha256/byteLength/verificationDate/purpose/kind;
- no fixture path escapes the pinned directory (`..`, rooted paths);
- directory contains exactly the approved set (manifest + README + 8 files);
- E1 and E2 fixture families are separate (no shared filenames, no cross-listing).

## 10. Forward-compatibility verdict

- Public response tolerates additive AI fields (`AdditionalFields`), pinned by test
  (`ai_contract_additive_field` deserializes into `PipelineAnalysisResponse.AdditionalFields`).
- AI request schema is closed (fail closed on unknown members — no speculative fields).
- No legacy behavior was loosened; all pre-existing Pipeline/request tests still pass (1382/1382).

## 11. Contract mismatch summary (verified, documented)

1. Public request vs AI 2.0 request: disjoint root member sets (public: `site_geojson` + 5 others;
   AI: `contract_version`, `site`, `objectives`, `designs`, `rules`, `rates`, `settings`,
   `compare`, `request_id`). Decision: keep the public contract; the AI request is the private
   transport (§5).
2. Public response vs AI result: different root members (see §6). Decision: keep the public
   response; no merge.
3. `PythonAnalysisPipelineRequest` vs AI 2.0 request: different models. Decision: no mapper added
   in E2 (§5).

## 12. Storage gap (documented only)

.NET B5 canonical key (unchanged): `tenants/{tenantId}/projects/{projectId}/{kind}/{artifactId}.{extension}`
(pinned by `AiContractArchitectureTests`).

AI request output prefix: `tenants/{tenant_id}/jobs/{job_id}` (private transport, not read by .NET).

**Technical recommendation (separate, requires owner confirmation):** the Backend keeps final
canonical keys or write descriptors; Python returns relative artifact paths plus bytes, SHA-256 and
content type; job ID is correlation metadata. This is a design item — nothing in E2 is implemented
in `ArtifactObjectKey`/`ArtifactStorage`.

## 13. Known gaps (documented only)

- Live analyse HTTP client — out of scope; E2 stops before it (§15).
- `/internal/v2/analyse` route — not added.
- HTTP error behaviors (409 job_running, 429 rate_limited, 503 busy, 504 deadline) — documented by
  AI. At the final `df668dd` baseline live analyse exists, but .NET work-route mappings remain
  deferred to PR-3; E2 adds none (§14).
- ProblemDetails behavior — unchanged unless a proven defect appears.

## 14. Forbidden in E2 (all off)

No HttpClient work routes; no `/internal/v2/analyse`; no `report`/`extract_plan`/`extract_rules`/
`insights`/`ask`/`chat`/`what-if`; no Worker executor or `AnalysisJob` execution; no automatic
retries, 14-minute deadline, or client-disconnect cancellation; no duplicate-job behavior; no
storage writes, `ArtifactStorage` changes, metadata persistence, DB entity/migration, public API
routes, frontend work, Python Docker/Compose, OpenAPI code generation, fake production results,
CLI production integration, Checkpoint 1, R3 or later phases.

## 15. Scope verdict

E2 is a contract-compatibility and evidence increment: pin + compare + document + test. No live
analyse transport, no storage integration, no worker execution.

## 16. Tests added or updated

- `AiContractFixtureIntegrityTests` (10 tests) — baseline integrity (§9).
- `AiContractVersionTests` (8 tests) — version verdict (§7).
- `AiContractRequestCompatibilityTests` (14 tests) — public request vs AI request (§4).
- `AiContractResponseCompatibilityTests` (6 tests) — public response vs AI result (§6).
- `AiContractArchitectureTests` (6 tests) — public/internal boundary (§12-13).
- `AiContractFixtures.cs` (helper), `Contract/manifest.json`, `Contract/README.md`, 8 pinned files.

## 17. Targeted and full test results

- `dotnet test --filter FullyQualifiedName~AiContract`: **65/65 passed** (E2 contract-compatibility suites).
- Full `Urbanova.UnitTests`: **1382/1382 passed** (Exit code 0).

## 18. Build, integration, hygiene

- Solution build `dotnet build backend/Urbanova.slnx`: **succeeded, 0 errors, 0 warnings** (recorded 2026-11-25).
- Integration/OpenAPI tests `PipelineAnalysisApiDocsTests`, `PipelineAnalysisEndpointsTests`,
  `PipelineAnalysisReadEndpointsTests`, `PipelineAnalysisRateLimitTests` (filter `FullyQualifiedName~PipelineAnalysis`):
  **60/60 passed** (recorded 2026-11-25).
- Repo hygiene: `git diff --check` — passed (no whitespace errors).
- Secret scan: no secrets in the diff (fixtures are upstream test values: currency `XTS`,
  `price_date` in 2026, source text "TEST VALUES - not real prices"; nothing credential-like).
