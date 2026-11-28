# E3: Private Contract 2.0 mapper + typed analyse client

Status: **implemented, tested, no commit/push** (owner decides when to merge). **Not connected to any Worker,
AnalysisJob execution, persistence, artifact write, public route, or production mock. No live analyse support is
claimed.**

- **.NET baseline:** `4ed7642d45a1b25154269f41ac8bde0f1a025a51` (branch `feat/e3-ai-analyse-client`, == `origin/main`,
  clean; Google Sign-In merge `4ed7642` in baseline; E1 `adf47a3`; E2 `0c1188d`; B5 `4d822d3`+`4d33d14` present).
- **Pinned AI baseline:** `https://github.com/Urbanoova/urbanova-1.1` @ **8d428521c5ef418e8e7f5d7bf8880efc2b057dd3**.
- **Pinned E2 evidence:** `backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/8d42852/Contract/` (schemas +
  `service_openapi.json` + analyse fixtures; `AiContractFixtureIntegrityTests` re-verifies hashes; unchanged).

> **Final S20 compatibility addendum (2026-11-28):** the final authoritative S20 baseline is
> `df668dd`, and live analyse is implemented there. Statements in this document that live work
> routes return 501, or that `busy` and `deadline` are mock-only, describe `8d42852` only and are
> superseded. E3 is already wire-compatible with live analyse: final request/response shapes,
> `X-Service-Key`, `X-Request-Id`, `output_prefix`, strict JSON, response-size limits, no
> `X-Mock-Scenario` in production, `files` metadata, `Retry-After`, real `timings.modules` and zero
> retries. **No E3 production behavior changes in this increment.** The following remain deferred to
> PR-3: `BusyMockOnly` → live `Busy`; `DeadlineMockOnly` → live `Deadline`; explicit 409
> `JobRunning`; explicit 429 `RateLimited`; explicit 502 `BadGateway` or equivalent; a work timeout
> that supports the 900-second Worker requirement; a quick-call timeout above the 60-second engine
> deadline; and a connection timeout separate from the work timeout. The current enum member names
> and source XML comments still reflect `8d42852` and are refreshed in PR-3. See
> `AI_S20_E1_E4_COMPATIBILITY.md`.

## 1. Source-of-truth precedence (applied)

For the currently implemented private AI Engine boundary, in order:

1. **Executable Python models, service code and tests** at AI SHA 8d42852 —
   `urbanova/service/models.py` (`AnalyseRequest`, `AnalyseResponse`, `OutputFile`, `Timings`, `ErrorBody`/`ErrorInfo`/
   `ErrorDetail`, `TENANT_PATTERN`, `_Strict`, `_Open`, `_prefix_matches`),
   `urbanova/engine/contract.py` (`AnalysisRequest`, `AnalysisResult`, `CONTRACT_VERSION="2.0"`,
   `ACCEPTED_REQUEST_VERSIONS`, all `Literal` enum sets, `_Strict`, `extra` rules, field ranges, `ClimatePeriod`),
   `urbanova/engine/api.py` (`validate_request`, `_project`, `_clean_period`, `_rules`, `_rates`, `_designs`,
   `_check_compare`, `MAX_FEATURES_PER_DESIGN`, `MAX_VERTICES_PER_REQUEST`, `_fingerprint`),
   `urbanova/service/app.py` (route `POST /internal/v2/analyse`, `PREFIX=/internal/v2`, `MAX_JSON_MB`, size limit,
   `not_yet`, mock wiring, `tag`),
   `urbanova/service/mock.py` (`SCENARIOS`, `SLOW_S=5.0`, canned error selection, `answer`, `X-Mock-Scenario`,
   `X-Mock`), `urbanova/service/errors.py` (`CODES`, `RETRY_AFTER_S`, `REQUEST_ID`, `_request_id`, `respond`,
   `body`, `request_id`, error handlers), `urbanova/service/auth.py` (`X-Service-Key`, `MIN_KEY_LENGTH=32`,
   constant-time compare, no key echo), `urbanova/projects.py` (`_clean_period`).
2. **Committed pinned JSON schemas** — `schemas/analysis_request.schema.json`, `schemas/analysis_result.schema.json`.
3. **Committed `service_openapi.json`.**
4. **Committed pinned examples/service fixtures** — `analyse.request.sample_site.json`, `analyse.request.nc01.json`,
   `analyse.request.invalid.json`, `analyse.response.sample_site.json`, `analyse.response.nc01.json`.
5. **Integration documentation.**

**Conflicts recorded; executable behavior wins for currently implemented behavior; no silent compatibility invention:**

- **ClimatePeriod span.** Pinned schema *text* says `end_year` "at most 30 years after start_year"; executable
  `_clean_period` rejects `end - start > 29`. E3 enforces `end_year - start_year <= 29` (and `start_year >= 1981`,
  `end_year >= start_year`). The upstream *schema model* `ClimatePeriod` itself does not bound the span; executable
  service validation does. `_clean_period` also rejects `end_year >= current year` (last completed calendar year);
  E3's mapper is **pure/deterministic** and reads no clock, so it does not enforce the "completed calendar year"
  rule — the upstream engine enforces it at call time. This is recorded, not silently dropped.
- **ErrorInfo openness.** Upstream `ErrorInfo`/`ErrorBody`/`ErrorDetail` are not `extra="forbid"`. E3 therefore
  **tolerates additive unknown error members exactly as upstream does**, while still rejecting duplicate members,
  wrong scalar types, unknown `code` values and missing required members (`code`, `message`, `retryable`).
- **AnalysisResult openness.** Upstream `AnalysisResult` is **not** `_Strict`; additive unknown members are tolerated.
  E3 keeps required-member validation intact while tolerating additive fields. `AnalyseResponse`, `OutputFile`,
  `Timings`, `AnalyseRequest`, `AnalysisRequest` and all nested request models are `_Strict` (`extra="forbid"`);
  `Dataset` is upstream additive-open and preserved verbatim.
- **Correlation.** Upstream uses `X-Request-Id` for `error.request_id` and `AnalysisRequest.request_id` for
  `result.request_id`; it does **not** require `X-Request-Id == request.request_id`. E3 **adds** stricter
  correlation (see §7). This does not change public contracts and does not claim upstream rejects mismatches.
- **Climate period ints.** Upstream `_clean_period` uses Python `int(...)` (truncating); E3 uses strict integer
  scalars. (Recorded.)
- **Contract version.** Upstream request schema accepts `1.0/1.1/1.2/1.3/2.0`; **E3 is Contract 2.0** and emits and
  accepts only `contract_version == "2.0"`; unsupported versions are rejected. The response `AnalyseResponse.
  contract_version` is upstream `Literal["2.0"]`. `AnalysisResult.contract_version` is a free string upstream; E3
  requires `"2.0"`.

**.NET remains authoritative for:** public APIs, authorization, `AnalysisJob`s, persistence, audit, orchestration,
B5 artifact storage, public error behavior. These are **unchanged** in E3.

## 2. Public and private contract boundary

**Public contracts unchanged:** `PipelineAnalysisRequest`, `PipelineAnalysisResponse`, `AnalysisJob`
submission/status/result contracts, public ProblemDetails. No public member added; no controller; no public route;
no public OpenAPI change. (`ArchitectureGuardTests`, `AiContractArchitectureTests`, `AiEngineBoundaryTests`,
`AiE3ArchitectureTests`, public-contract tests all green.)

**Private AI transport contracts (E3, all `internal`, namespace `Urbanova.Application.AiEngine.Contract2`):**
exact snake_case wire names; required vs optional match upstream; strict scalars; exact enum strings (integer enums
rejected); numeric ranges; bounded collections; closed request; additive response unknowns tolerated; no binary
artifact content; no `HttpClient`/ASP.NET in Application; not in Domain; not referencing Python runtime; not reusing
**`PythonAnalysisPipelineRequest`** (E1 legacy/incompatible: six members `project_name`, `boundary_geojson`,
`analysis_year`, `analysis_month`, `description`, `config`, pipeline-4.0; NOT Contract 2.0). E3 adds a **distinct
private** Contract 2.0 model and proves by tests the legacy model is not used. E2 itself records the mismatch
(§5 there).

### 3. Private Contract 2.0 types added (internal)

- **`AiAnalyseEnvelope`** (upstream `AnalyseRequest`): `job_id` (UUID, canonical lowercase), `tenant_id`
  (`^[A-Za-z0-9_-]{1,64}$`), `output_prefix`, `request`. (`AiContractAnalysisRequest`.)
- **`AiContractAnalysisRequest`** (upstream `AnalysisRequest`, `_Strict`): `contract_version="2.0"`; `request_id`
  (optional upstream, max 64; E3 always sets = correlation); `site` (`AiContractSite`: `latitude` [-90,90],
  `longitude` [-180,180], `boundary` GeoJSON open, `verified_site_area_m2` >0 nullable, `climate_period`
  `AiContractClimatePeriod` {`start_year`≥1981, `end_year`, span≤30}); `objectives` (closed `AiContractObjective`,
  bounded ≤7, E3 requires explicit non-empty); `designs` (≤6 `AiContractDesign`: `id` `^[A-Za-z0-9_.:-]+$` 1-64,
  `name` 1-160, `kind` `baseline|alternative`, `features` GeoJSON FeatureCollection ≤5000; ≤1 baseline; unique ids);
  `rules` (`AiContractRules`: `verified` ≤1/`AiContractRuleType`, `AiContractRuleSource` `document`+`page`≥1+`text`,
  `value` finite, `unverified_count`≥0, `conflicting_plot_areas_m2` bounded); `rates` (`AiContractRate`, ≤256;
  `AiContractQuantityType`, `unit`, `rate`≥0, `currency` 3, `price_date` YYYY-MM-DD, `source`, `region`,
  `maintenance_per_year`≥0); `settings` (`AiContractSettings`, all optional; `AiContractModuleName`; `hot_months`
  1-12; `budget_amount`>0 + `budget_currency` 3); `compare` (`AiContractCompareRequest`: `baseline_id`,
  `alternative_ids` 1-5, `AiContractCriterion` `metric`+`weight`>0, `budget_amount`>0+`budget_currency`; cross-checks
  against designs). No invented members.
- **`AiContractAnalyseResponse`** (upstream `AnalyseResponse`, `_Strict`): `job_id`, `contract_version="2.0"`,
  `result`, `files`, `timings`.
- **`AiContractAnalysisResult`** (upstream `AnalysisResult`, required members validated; additive tolerated):
  `contract_version`, `engine_version`, `analysis_version`, `request_id`, `input_fingerprint`, `generated_at`,
  `usage_context` (`non_commercial_evaluation|commercial`), `status` (`succeeded|partially_succeeded|failed`),
  `designs`, `datasets`, `provider_requests`, `comparison`, `warnings`, `limitations`. **All 14 preserved.**
  Large scientific sections (`designs`, `datasets`, `provider_requests`, `comparison`) preserved verbatim as raw
  JSON; nothing scientific discarded; no binary. `AiContractAnalysisStatus`, `AiContractUsageContext`.
- **`AiContractOutputFile`** (`OutputFile`, `_Strict`): `path` (relative), `media_type`, `bytes`≥0, `sha256`
  `^[0-9a-f]{64}$`; **all four required** (a missing `bytes` is rejected, never defaulted to 0).
  **File metadata only; no file content.**
- **`AiContractTimings`** (`Timings`, `_Strict`): `total_s`≥0, `modules` (default `{}`). Preserved when provided.
- **`AiContractErrorBody`** (`ErrorBody`): `error`; **`AiContractErrorInfo`**: `code` (closed set incl. `bad_json`,
  `unauthorised`, `not_found`, `job_running`, `too_large`, `unsupported_file`, `invalid_request`, `rate_limited`,
  `cancelled`, `internal`, `not_implemented`, `busy`, `not_ready`, `deadline`), `message`, `details`, `request_id`
  (nullable), `retryable`; **`AiContractErrorDetail`**: `loc` (strings and/or integers) + `msg`. Strict scalars,
  duplicate rejection, known-code validation and required members; additive unknown members tolerated (upstream
  is not `extra="forbid"`).

### 4. Mapping input ownership (`AiAnalyseMappingInput`, internal; pure `AiAnalyseMapper`, no Infrastructure/network/storage/clock)

**Server-owned orchestration context (validated; not accepted from public caller):** `contract_version` (always
"2.0"); `tenant_id`; `job_id`; `request_id` (correlation authority == X-Request-Id); `output_prefix` (computed;
optional `OutputPrefixClaim` checked, not authoritative); `request_id` inside nested request set = correlation.
Approved server-owned settings already established in .NET design may be passed explicitly; **no others.**

**Supplied by existing .NET analysis input / explicitly required internal inputs:** `site`, `objectives`, `designs`,
`rules`, `rates`, `settings`, `compare` are taken only when explicitly supplied; `site` + `objectives` are required.

**Not safely derivable (fails closed; never invented; not added to public API):** site latitude/longitude,
`site_area`/`verified_site_area_m2`, `boundary`, `climate_period`, designs/design features, objective selection,
verified planning rules + `unverified_count`, rates (and their `source`/`currency`/`price_date`), analysis settings,
comparison selection, production artifact identifiers, tenant/job identity. The public six-field
`PipelineAnalysisRequest` cannot supply Contract 2.0 fields; E3 uses the explicit internal mapping-input model and
**does not map from `PipelineAnalysisRequest`** (no speculative defaults; **no silent `main_concerns`**, no invented
site area, no invented rates, no invented verified rules). `AiEngineService:ServiceKey` and the `AiEngineService`
host config are server-owned, never in mapping input.

### 5. Output prefix (`tenants/{tenant_id}/jobs/{job_id}`)

- **E3 `output_prefix` is the private AI workspace prefix required by the pinned mock contract** (upstream
  `_prefix_matches`, exactly `tenants/<tenant_id>/jobs/<job_id>`; job id canonical lowercase UUID). Exact format
  enforced; tenant/job mismatch rejected; invalid identifiers rejected.
- **It is NOT the final B5 canonical artifact key.** B5 `ArtifactObjectKey`
  (`tenants/{t:N}/projects/{p:N}/{kind}/{artifactId:N}.{ext}`, `ArtifactStorage`, storage providers, `ArtifactScope`)
  is **untouched** in E3.
- **E3 does not write artifacts.** **E3 only parses returned relative file metadata** (`AiContractOutputFile`).
- **The final artifact descriptor / translation handshake remains an owner + upstream decision** (E2 §12 recorded
  recommendation; unresolved; see §11).

### 6. Typed client (`IAiEngineAnalyseClient`, internal; `AiEngineHttpAnalyseClient`, Infrastructure)

- **`AnalyseAsync(AiAnalyseEnvelope, string requestId, CancellationToken)`** — naming consistent with E1 `*Async`.
- **POST exact route `/internal/v2/analyse`.** Content-Type `application/json` (UTF-8). No public route.
- **`X-Service-Key`: exactly one**, from `AiEngineService:ServiceKey`; **no `Jwt:Key` fallback; no
  `AiEngine:BridgeKey` fallback; no committed key; no default external host; feature disabled by default;**
  `AiEngineService` section reused. Key never logged, never in exception.
- **`X-Request-Id`: exactly one**, `requestId`. **No `X-Mock-Scenario` in production code** (scrubbed); no
  production mock mode; no `X-Mock-Scenario` setting; unknown scenario not sent. **No automatic retry.**
- **Automatic redirects disabled** (`AiEngineProbeHttpClientHandler.AllowAutoRedirect=false`, dedicated HttpClient;
  key can't follow redirect). `ResponseHeadersRead`.
- **Caller cancellation rethrown unwrapped; timeout classified `Timeout` separately.** Client safety timeout
  `WorkRequestTimeoutSeconds`. **No disconnect-cancellation semantics claimed** (not implemented upstream).
- Reuses existing strict-JSON approach; **does not weaken public Pipeline JSON policy.**

## 7. Request correlation (verdict)

- `X-Request-Id` non-empty; safe bounded `^[A-Za-z0-9._:-]{1,64}$`; exactly one header; .NET is the correlation
  authority. `request.request_id` **must match** the submitted `X-Request-Id`. contract_version envelope checked.
- `result.request_id` **must match** submitted request (mismatched success fails closed); echoed `X-Request-Id`
  response header, if present, must match. `error.request_id` **preserved when present**. **No request id sourced
  from untrusted response replaces .NET correlation state.**
- `job_id` response must match submitted job; tenant/job/output_prefix consistent; unsupported version rejected.
- `input_fingerprint` preserved; warnings/limitations preserved; file metadata preserved; timings preserved.

## 8. Request & response size limits (verdict)

- **`MaxAnalyseRequestBytes`** (default **4 MiB**, bounded 1..32 MiB): serialized UTF-8 length checked **before
  transport**; exactly-max accepted; +1 rejected before network. (Upstream `MAX_JSON_MB`=10 MiB separately; E3 is
  stricter by choice; not invented compatibility.)
- **`MaxAnalyseResponseBytes`** (default **8 MiB**, bounded 1..32 MiB): **evidence-backed above pinned NC-01
  response size 3,129,919 bytes with headroom; not unbounded.** Declared `Content-Length` above max rejected
  **before body consumption**; **missing Content-Length / chunked still capped during streaming**; exactly-max
  accepted where valid; +1 rejected; **oversized body not in exception.** **Error responses subject to same cap.**
  Pinned NC-01 parses within default.
- **`WorkRequestTimeoutSeconds`** (default **30**, bounded 1..600; **temporary client safety bound, NOT implemented
  upstream semantics; NOT the future 14-minute live deadline**; not an AI Engine live SLA). Official mock `slow`=5s
  used for timeout/cancellation tests only.
- E1 probe limits (`MaxResponseBytes`, `ProbeTimeoutSeconds`) unchanged; E3 limits are separate, narrowly scoped.

## 9. JSON strictness (verdict)

Strict serializer options **specific to this boundary** (not the public Pipeline policy): case-sensitive; exact
snake_case; no comments; no trailing commas; strict number handling (no string↔number coercion); enum strings only
(integer enums rejected); bounded max depth (64); **duplicate member rejection before normal deserialization**
(`JsonDocumentOptions.AllowDuplicateProperties=false` + `JsonSerializerOptions.AllowDuplicateProperties=false`);
**NaN/Infinity rejected** (non-JSON tokens + non-finite doubles + strict number); **malformed UTF-8/JSON rejected**;
no permissive coercion; no raw body logging. Request closed (`UnmappedMemberHandling.Disallow`); response additive
unknowns tolerated; **every upstream-required request/error member is `[JsonRequired]`** (envelope `job_id`,
`tenant_id`, `output_prefix`, `request`; request `contract_version`, `site`; site lat/lon; design/rule/rate/compare
required members; ErrorBody `error`, ErrorInfo `code`/`message`/`retryable`, ErrorDetail `msg`), so a missing required
member can never silently default. Post-deserialize checks additionally validate non-empty/in-range values and the
supported contract version.
No binary in DTOs. GeoJSON `features`/`boundary` open objects preserved verbatim (not re-typed); `comparison`
preserved; `datasets` additive-open preserved.

## 10. Error behavior (verdict)

`AiEngineAnalyseFailureKind` stable categories. Upstream `ErrorBody` parsed with strict scalars, duplicate rejection,
known-code validation and required-member checks, while tolerating additive unknown members as upstream does.
**Preserve:** HTTP status;
upstream `code`; `message`; `details` (`loc` string/int + `msg`); `request_id` (when present); `retryable`;
**Retry-After** (`RetryAfterRaw` verbatim + `RetryAfterSeconds` when well-formed non-negative delta-seconds;
malformed raw preserved, seconds null; no auto-retry). **No raw response body in exception; no key.**

Evidence-backed statuses + codes: **400 bad_json; 401 unauthorised; 404 not_found; 413 too_large; 415
unsupported_file; 422 invalid_request; 500 internal; 501 not_implemented; 503 not_ready; 503 busy (mock-only);
504 deadline (mock-only).** `not_implemented` → `NotImplemented`, `LiveNotImplemented=true`. Any other
status/code (e.g. upstream-listed **409 job_running**, **429 rate_limited**, **499 cancelled**) → `UpstreamError`
with ErrorBody preserved; **no production mapping claiming live support; not retried.** (`CODES`/`RETRY_AFTER_S`
evidence recorded; live-not-implemented ones not exposed as live.)

## 11. Mock-only status + verified upstream gaps (historical at pinned AI SHA 8d42852)

> This section is historical. At `df668dd` live analyse is implemented; live `busy`, `deadline`, 409
> `job_running` and 504 behavior exist upstream, while `rate_limited` remains in the error contract
> without a service work route that emits it. The engine's analysis deadline is 840 seconds by
> default (14 minutes). The .NET taxonomy and timeout refresh is deferred to PR-3.

- **At `8d42852`, official mock mode implemented analyse contract behavior and live work routes
  returned 501** (`not_implemented`; "analyse is not available in live mode yet"). **E3 was not live
  analyse at that historical baseline.**
- Mock scenarios: **`error_422`, `error_503`, `error_504`, `slow`** (slow=5s then normal). **`error_503`→`busy`;
  `error_504`→`deadline`.** Unknown scenario → 422 (mock); **production never sends `X-Mock-Scenario`.**
- **`busy` 503 is mock-only** at this baseline; **`deadline` 504 is mock-only**; **501 is live-route-not-implemented.**
- **Live `409 job_running`, `429 rate_limited`, live `503 busy`, live `504 deadline`, 14-minute live deadline, and
  live disconnect cancellation are NOT implemented upstream** and NOT implemented/exposed by E3.
- **Final artifact storage handshake unresolved** (what `output_prefix` workspace → final B5 key translation is;
  Python returns relative paths + bytes + sha256 + content type in live; mock returns canned metadata; final
  artifact descriptor ownership is an owner/upstream decision). **No AI Docker image exists.** E3 writes nothing.
- **Test-only mock scenario mechanism** lives only in test assemblies; not in production DI; not configurable; not
  public. Tests use in-memory `HttpMessageHandler` + pinned fixtures; production never emits `X-Mock-Scenario`.

## 12. Scope: no Worker, no persistence, no artifacts, no public route

- **No AnalysisJob Worker execution; no job claim-to-client wiring; no terminal transitions; no `AnalysisJob`
  changes; no Domain change.**
- **No result persistence; no DB entity; no migration; no audit change.**
- **No artifact upload/write; no B5 `ArtifactStorage` change; no storage provider change; no final storage handshake.**
- **No public controller/route; no public OpenAPI change; no frontend; no automatic retry; no production mock.**
- **No Python Docker/Compose; no OpenAPI codegen; no extract-plan/extract-rules/report/insights/ask/chat/what-if;
  no fake production result; no CLI production integration; no Checkpoint 1; no R3-B or later.**
- **E1 probe behavior intact; E2 snapshots unchanged; Google Sign-In untouched; report-test fixes untouched.**

## 13. Configuration (`AiEngineService`, E1 section; feature disabled by default; no host/key defaults)

E3 adds only narrowly scoped: **`WorkRequestTimeoutSeconds`** (1..600, default 30, temp client bound not upstream
SLA), **`MaxAnalyseRequestBytes`** (1..32 MiB, default 4 MiB), **`MaxAnalyseResponseBytes`** (1..32 MiB, default
8 MiB). No production mock scenario; no `X-Mock-Scenario`; no new credential source; validation messages never
reveal credentials. DI registers `IAiEngineAnalyseClient`→`AiEngineHttpAnalyseClient` (dedicated HttpClient;
redirects disabled); **no Worker registration.**

## 14. Remaining owner decisions

1. Whether/when to enable live AI Engine (live analyse exists at `df668dd`; the 14-minute engine
   deadline is not a .NET SLA; `usage_context` `non_commercial_evaluation` vs `commercial` policy).
2. **Final artifact descriptor / output_prefix→B5 translation handshake** (unresolved; .NET B5 authoritative).
3. Source of truth for `tenant_id` mapping (.NET org/project vs upstream tenant; B5 `ArtifactScope` tenant).
4. Which `tenant`/`job` `request_id` correlation id to use operationally; `X-Request-Id` issuance policy.
5. Objective selection, verified-planning-rule, rate, and analysis-settings sourcing (E3 requires explicit; never
   invents); site latitude/longitude + boundary source; `verified_site_area_m2`; `climate_period`.
6. Whether to adopt upstream contract 1.x accepted-request versions (E3 is 2.0-only).
7. `WorkRequestTimeoutSeconds` actual operational value; upstream `MAX_JSON_MB`; upstream 14-min live deadline
   (unimplemented); disconnect-cancellation (unimplemented); 409/429 live (unimplemented).
8. Whether to retain additive unknown response fields (currently tolerated); `job_running`/`rate_limited` handling
   when upstream later implements them.

## 15. Remaining upstream dependencies

- At `8d42852` (historical): official mock baseline only; live analyse returned 501; no
  `AiEngineProbe`-style live semantics; `not_ready` 503 (probes) vs `busy` 503 (mock) distinction;
  `Retry-After` values (30/60) mock-known; final artifact storage handshake; no AI Docker image;
  `X-Mock-Scenario` mock-only; canned responses echo only `job_id` (not `request_id`) in mock → E3
  requires caller to submit matching `request_id`. At `df668dd` live analyse exists and the final
  artifact handshake remains unresolved; PR-3 owns the taxonomy/timeout refresh.

## 16. Exact prerequisites for the next increment (not E3)

Before any AnalysisJob-Worker wiring / persistence / storage step, the owner must confirm: (a) live upstream
analyse implemented — satisfied at `df668dd`; (b) final artifact storage handshake + output_prefix→B5 key
translation ownership; (c) `tenant_id` source + correlation-id issuance; (d) explicit
objective/rules/rates/settings sourcing (no invention); (e) live error semantics for 409/503-busy/
504-deadline + disconnect cancellation + the 14-minute analysis deadline — upstream behavior exists at
`df668dd`; 429 and 502 remain defensive mappings — but the .NET taxonomy/timeout mapping is PR-3;
(f) authorization policy; (g) `usage_context` policy. E3 provides only the pure mapper + typed client; it
persists nothing and writes nothing.

## 17. Tests added (E3; deterministic; pinned E2 fixtures; no network)

- `AiAnalyseMapperTests` — sample-site + NC-01 pinned; stable JSON; server-owned tenant/job/request; exact
  output_prefix; output-prefix-claim mismatch; invalid identifiers; missing required; non-finite; ranges; bounds;
  `settings.modules` undefined enum rejected; `settings.hot_months` 1-12 enforced; duplicate hot months preserved
  (upstream does not require uniqueness); no speculative default; `PipelineAnalysisRequest` unchanged;
  `PythonAnalysisPipelineRequest` not used; pinned invalid negative.
- `AiContract2ModelTests` — exact member/wire names; required vs optional; versions; enums; integer-enum rejected;
  strict scalars; closed request; duplicate; NaN/Infinity; comments/trailing; case; max depth; malformed UTF-8;
  missing required request members (`job_id`, `tenant_id`, `output_prefix`, `request`, `contract_version`, `site`,
  latitude/longitude) rejected; missing `files[].path/media_type/bytes/sha256` rejected; additive; required
  result sections; no binary.
- `AiAnalyseClientRequestTests` — route/POST; content-type; exactly one `X-Service-Key`; exactly one `X-Request-Id`;
  no `X-Mock-Scenario`; snake_case; correlation; size exact/+1 before network; no retry; no production mock.
- `AiAnalyseClientResponseTests` — pinned sample-site + large NC-01; required sections preserved; status
  `succeeded`/`partially_succeeded`/`failed`; request_id match; fingerprint; warnings/limitations; file metadata;
  timings; additive; unsupported version; malformed; missing section; response cap (Content-Length; chunked;
  exactly-max; +1; missing length); oversized error.
- `AiAnalyseClientErrorTests` — 400/401/404/413/415/422/500/501/503 not_ready; mock-only 503 busy; mock-only 504
  deadline; 501 live; no 409/429 live; Retry-After delta; malformed Retry-After; details; request_id; retryable;
  strict scalars/duplicates/known codes; additive error members tolerated; no raw body; no unknown code; no retry.
- `AiAnalyseClientCancellationTests` — caller cancellation unwrapped; pre-cancelled; timeout distinct; slow; no retry; one attempt.
- `AiAnalyseClientSecurityTests` — redirects disabled; redirect not followed; key not in exception; no credential
  fallback; DI registers the analyse client as a singleton without network/Worker; no production mock option;
  narrow port; no public route/controller/OpenAPI; no legacy; Application transport-free; no Worker/persistence/B5-write.
- `AiAnalyseClientOfficialMockTests` + test-only `OfficialMockScenarioHandler` — sample-site; error_422; error_503;
  error_504; slow; unknown-not-sent; test-only.
- `AiE3ArchitectureTests` — internal private contracts; Application no transport/persistence/ASP.NET/Infrastructure;
  no Domain leak; no Worker; no B5 write; no migration; no legacy; no binary; B5 key pinned; E1 intact; no public route.
- Regression: E1 (`AiEngine*`), E2 (`AiContract*`), Pipeline request/response/fixture, architecture, Google Sign-In,
  B5 storage suites unchanged and green.
- These tests still pin the historical `8d42852` classification (501 live, mock-only `busy`/`deadline`,
  no 409/429 live mapping). PR-3 updates the taxonomy and these assertions together; this increment does
  not change E3 production behavior.

## 18. Conflicts recorded (not silently resolved)

See §1. Public .NET not changed to mirror Python; executable behavior wins for implemented behavior; documented-only
and live gaps recorded in §11; no invented compatibility.
