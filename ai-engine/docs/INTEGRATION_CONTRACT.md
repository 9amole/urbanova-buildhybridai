# URBANOVA integration contract (for the backend team)

**Contract version 2.0: final for S20.** The stable baseline is the image `ghcr.io/urbanoova/urbanova-engine:sha-bf47420`
(tested end to end on case study NC-01; additions since `sha-3073873` are the time budget and AI evidence `ev-3` below).
From here on, changes are only 2.x additions (new optional fields or routes) or a 3.0 announced in advance. CI's
contract guard fails any change to `schemas/` or `examples/service/` that doesn't also change this document.

This document lists what the backend can call, what goes in and what comes back. Part A is the
engine **service**, which the backend's job worker calls (ADR-003). Part B is the same engine as a Python library, for
Python callers and for reference. For the reasons behind it, ownership and operations, see [HANDOFF.md](HANDOFF.md).
For the methods, see [METHODOLOGY.md](METHODOLOGY.md).

The machine-readable source of truth is:
- `urbanova/engine/contract.py` and `urbanova/service/models.py` (Pydantic models);
- the files generated from them:
  - `schemas/analysis_request.schema.json`;
  - `schemas/analysis_result.schema.json`;
  - `schemas/service_openapi.json`;
- `examples/service/`: one real request and response per endpoint, plus error examples.

A test fails if these files fall out of date or an example stops matching. Where this document and the schemas differ,
the schemas win.

---

# Part A — The engine service (contract 2.0)

## A1. Endpoints

The service runs on a private network only, on port 8080. Every route except `/internal/health` needs the
`X-Service-Key` header. Bodies are JSON (UTF-8), except the two extract routes, which take `multipart/form-data`. Send
`X-Request-Id` (letters, digits and `._:-`, at most 64 characters); the service echoes it, or makes one, in the
response and its logs.

| Route | What it does | Deadline | Example |
|---|---|---|---|
| `POST /internal/v2/analyse` | Runs one analysis job | 14 min | `analyse.request.sample_site.json` → `analyse.response.sample_site.json` (also `nc01`) |
| `POST /internal/v2/extract-plan` | Drawing (GeoJSON, or DXF + EPSG) → reviewable features. Form fields: `file`, `site` (JSON text), `epsg`, `tenant_id` | 60 s | `extract_plan.*` |
| `POST /internal/v2/extract-rules` | Planning document (PDF; scans read by OCR) → rule candidates. Form fields: `file`, `tenant_id`. Scanned pages beyond the time budget are listed in `pages_not_read` and `warnings`: **show them to the user** ("not read" is not "no conditions") | 60 s | `extract_rules.*` |
| `POST /internal/v2/ai/insights` | Insights for a stored result | 60 s | `ai_insights.*` |
| `POST /internal/v2/ai/ask` | One question about a stored result | 60 s | `ai_ask.*` |
| `POST /internal/v2/ai/chat` | One chat turn (history of at most 20 turns) | 60 s | `ai_chat.*` (and `ai_chat.*.other_site.json`) |
| `POST /internal/v2/ai/what-if` | `mode: parse`: a sentence → a structured change (needs AI). `mode: apply`: changes a copy of the design (no AI) | 60 s | `ai_what_if.parse.*`, `ai_what_if.apply.*` |
| `POST /internal/v2/report` | Report PDF and HTML, English or Arabic, written to the FileStore under `output_prefix`. Send the stored `result` **and** the `request` that produced it (the site, design drawing, verified rules and test-price flag come from it); `insights` (a stored ai/insights answer) is optional | 60 s | `report.*` |
| `GET /internal/health` | Liveness, **no key needed** | — | `health.json` |
| `GET /internal/ready` | Checks Tesseract, config, shape model, output folder, free disk, AI providers and data providers, without calling anything outside. 200 unless a check fails, then 503 `not_ready` (details in [SERVICE.md](SERVICE.md)) | — | `ready.json` |

**`analyse` envelope:**
- **Request:**
  - `job_id`: a UUID;
  - `tenant_id`: 1–64 characters, `A-Z a-z 0-9 _ -`;
  - `output_prefix`: exactly `tenants/<tenant_id>/jobs/<job_id>`;
  - `request`: an `AnalysisRequest`, contract 1.x or 2.0 (Part B §3).
- **Response:**
  - `job_id`, and `contract_version` `"2.0"`;
  - `result`: an `AnalysisResult`;
  - `files[]`: each with `path` (relative to `output_prefix`), `media_type`, `bytes` and `sha256`;
  - `timings`: `total_s` and `modules`.
- **Files:** the engine writes them straight into the shared bucket under `output_prefix`. `files[].bytes` is a **size**, not the content: large rasters never travel in the HTTP response.
- **Live since S20 Step 4:** the 14-minute deadline (504), the concurrency limit (503 `busy`), the duplicate-job guard (409), and the stop when the caller disconnects. The result equals a library `analyse()` call on the same request JSON.

**AI endpoints:**
- **The engine keeps nothing between calls:** the backend sends the stored `result` each time.
- **`ai_allowed` defaults to `false`:** the automatic answer, and no AI provider is called. `local_only: true` uses local models only.
- **Answer fields:** every answer has `generated_by`:
  - `ai`: written by a model and checked against the result;
  - `fallback`: the automatic answer, with `fallback_reason` of `ai_disabled`, `ai_quota`, `ai_failed` or `local_only_unavailable`;
  - `rule`: a fixed refusal, for example a prediction question or another site.
- **Per-user daily AI limit (60):** counted by the backend, not the engine.

**What the engine keeps:** only two caches.
- AI answers, per tenant (`tenant_id`), deleted after 24 h by default.
- Public provider data (weather, OpenStreetMap), with a lifetime per provider.

It keeps no request, result, upload or question after a call ends.

**`search` on recommendations (contract 2.0):** a recommendation with an optimised placement says how it was searched.
- **Trees:** `grid_step_requested_m`, `grid_step_used_m`, `candidates_evaluated`, `max_candidates`, and `mode`. `capped` means the grid was coarsened on a large area; `exhaustive` means every candidate was tried.
- **Shade structures:** `centres_evaluated` and `rotations`.
- **The package** (`designs[].package.search`) lists the searches of the options it chose.

**Time budget (engine service).** The intervention options of each design get an equal share of the time left before
the analyse deadline, less a reserve for what follows (basis `interventions.time_budget_reserve_s`, 120 s). When a
share is used up, the result stays a 200 with these changes:
- **No further optimised placement:** a search already made reports `mode: capped`, and the hotspot's `notes` say
  "Optimised placement stopped: the time budget …".
- **Remaining hotspots left out:** hotspots not yet started get no options, each with a line in `not_optimised`.
- **Module status:** `interventions` is `partial`, with a warning that gives the counts.

Without a deadline (the CLI, the app) there is no budget. The service also stops a cancelled job between two options,
so a 504 frees the worker within seconds.

## A2. Errors (one shape)

```json
{"error": {"code": "invalid_request", "message": "plain words", "details": [{"loc": ["request", "site", "latitude"], "msg": "..."}],
           "request_id": "...", "retryable": false}}
```

| HTTP | `code` | When | Worker retries? |
|---|---|---|---|
| 400 | `bad_json` | Body is not JSON, or multipart is broken | no |
| 401 | `unauthorised` | Missing or wrong `X-Service-Key` | no |
| 409 | `job_running` | The same `job_id` is already running | no (log it) |
| 413 | `too_large` | Upload over `URBANOVA_MAX_UPLOAD_MB` (25), or JSON over `URBANOVA_MAX_JSON_MB` (10) | no |
| 415 | `unsupported_file` | A file type the engine cannot read | no |
| 422 | `invalid_request` | Request checks failed; `details[].loc` points at the field | no |
| 500 | `internal` | Unexpected error (generic message; the detail is in the logs) | no |
| 499 | `cancelled` | The caller went away (logged only; nobody receives it) | — |
| 503 | `busy` / `not_ready` | Concurrency full, or a required dependency failed | **yes**, after `Retry-After` |
| 504 | `deadline` | The 14-minute deadline passed | **yes**, like a timeout |

Retry only on 502, 503, 504 and network timeouts: at most 2 retries (ADR-003).

**Corrections to the first Work Brief:**
1. When a data provider (satellite, weather, OSM) is down, `analyse` returns **200** with `status: partially_succeeded` and the module marked unavailable with its reason. Map it to `completed_with_warnings`. 503 means "busy, retry", not "provider down".
2. When AI is out of quota, the AI endpoints return **200** with the automatic answer (`generated_by: "fallback"`, `fallback_reason: "ai_quota"`), not 429.
3. `files[].bytes` is a size; the files are already in the bucket under `output_prefix` when the call returns.
4. There is a sixth work endpoint: `POST /internal/v2/report`.
5. New codes to handle: 409, 413, 415 and 504 (retry 504 like a timeout).
6. Every call also sends `tenant_id`, used for cache isolation and logs only.

## A3. Mock mode (build against it now)

```bash
URBANOVA_SERVICE_MODE=mock URBANOVA_SERVICE_KEYS=<a key of 32+ characters> python -m urbanova.service
```

- **Real checks, canned answers:** mock mode checks the key and the request exactly as the live service will (same models, same engine checks, same error codes). It then returns the matching example from `examples/service/` instead of running the engine.
- **Testing retries:** the `X-Mock-Scenario` header is `error_422`, `error_503`, `error_504` or `slow` (5 s delay, then the normal answer).
- **Checking a request without the service:** `python -m urbanova.engine validate request.json` checks a request exactly as `analyse` does before any module runs. Exit 0 means valid; exit 2 prints the field errors as JSON.

---

# Part B — The engine as a Python library (for Python callers and for reference)

## 1. What you integrate

| Surface | Call | Needs network | Needs a database |
|---|---|---|---|
| Plan import | `urbanova.engine.extract_plan(filename, bytes, site, epsg=None)` | no | no |
| Planning-document import | `urbanova.engine.extract_rules(filename, bytes)` | no (scanned pages need the Tesseract program on the server) | no |
| **Analysis** | `urbanova.engine.analyse(request, output_dir)` | yes (open data providers) | no |
| AI insights | `urbanova.ai.generate_insights(bundle, ai_allowed, local_only)` | AI provider | no |
| AI single question | `urbanova.ai.answer_question(bundle, question, ai_allowed, local_only)` | AI provider | no |
| AI chat turn | `urbanova.ai.chat_turn(bundle, question, history, ai_allowed, local_only, comparison)` | AI provider | no |
| Help assistant | `urbanova.ai.support.turn(user, text, history, page, project_id)` | AI provider (free Groq pool by default) | yes: reads users and projects (§5b) |
| Result → AI input | `urbanova.ai.bundle_from_result(result, design_id)`, `comparison_from_result(result)` | no | no |

For callers outside Python, the same engine calls run from the command line. They read and write JSON, and the exit
codes are 0 for success, 2 for invalid input (the errors are printed as JSON) and 1 for an unexpected error:

```bash
python -m urbanova.engine analyse request.json --out out/ --result out/result.json
```

```bash
python -m urbanova.engine extract-plan plan.dxf --lat 30.12 --lon 31.85 --epsg 32636
```

```bash
python -m urbanova.engine extract-rules conditions.pdf
```

```bash
python -m urbanova.engine validate out/result.json
```

```bash
python -m urbanova.engine schema --out schemas/
```

You own users, authentication, roles, projects, file storage, the result database, the job queue and the UI. The engine
owns analysis, input validation of analysis requests, and provider retries and caching inside a call.

## 2. End-to-end flow

```
upload plan ──► extract_plan ──► person reviews features ──┐
upload PDF  ──► extract_rules ─► person verifies rules ─────┤
enter unit rates (quoted only) ─────────────────────────────┤
                                                            ▼
                         build AnalysisRequest (1 baseline + ≤ 5 alternatives)
                                                            │   background worker, 1–2 min with live data
                                                            ▼
                                   analyse(request, output_dir) ──► AnalysisResult + files in output_dir
                                                            │
                     store result; serve layers from output_dir; show the provenance and limitations
                                                            │
             bundle_from_result(result, design_id) ──► generate_insights / chat_turn (optional, AI)
```

1. **Plans.**
   - `extract_plan` returns `{"detected_type", "warnings", "features": FeatureCollection, "summary"}`.
   - Show every feature's `review_status`, `classification_confidence` and `issues` to a person.
   - A DXF without declared units is flagged `units_unconfirmed`. `analyse()` refuses those features until a person
     confirms metres and you drop the flag.
   - PDF and image plans are reference-only.
2. **Rules.**
   - `extract_rules` returns `{"pages", "pages_with_text", "pages_read_by_ocr", "ocr_available", "candidates",
     "conflicts", "issues"}`. Each candidate keeps its exact wording and page.
   - **Scanned pages (contract 1.3):** pages without a text layer are read by Tesseract OCR when it is installed
     (`apt install tesseract-ocr tesseract-ocr-ara`; optional `URBANOVA_TESSERACT` = program path,
     `URBANOVA_TESSDATA` = language-data folder). `pages_read_by_ocr` lists them with `mean_word_confidence`. Their
     candidates have `source: "ocr"` and `confidence: "low"`, with a note asking the user to compare the value with that
     page: show the page next to the candidate. Without Tesseract, `ocr_available` is false and scanned pages are listed
     in `issues` as unread.
   - Only rules a person has verified go into the request (`rules.verified`).
   - Send the number of still-unverified candidates (`rules.unverified_count`) and any unresolved conflicting plot
     areas.
3. **Rates.** Use quoted rates only. The engine never invents a price; a quantity without a rate comes back as
   `price_required`.
4. **Analyse.**
   - Run it in a worker, not in a web request.
   - Give each call its own `output_dir`. Calls are safe in parallel threads or processes.
5. **Store and present** (§4 lists the rules the UI must follow).
6. **AI text** (optional, §5) runs on the stored result. Analysis never depends on it.

## 3. Request — `AnalysisRequest`

```jsonc
{
  "contract_version": "1.1",            // "1.0" is still accepted
  "request_id": "your-id",              // optional; echoed back
  "site": {
    "latitude": 30.12, "longitude": 31.85,               // WGS 84
    "boundary": { /* GeoJSON Polygon/MultiPolygon or Feature/FeatureCollection holding one */ },
    "verified_site_area_m2": null,                       // plot area from a verified document, overrides the boundary area
    "climate_period": { "start_year": 2020, "end_year": 2024 }  // default: last 5 complete years
  },
  "objectives": ["main_concerns"],      // main_concerns | surface_heat | vegetation | shade | compare_alternatives | planning_compliance | data_gaps
  "designs": [                          // 0 = site-only; at most 1 baseline + 5 alternatives
    { "id": "baseline", "name": "Original design", "kind": "baseline",
      "features": { "type": "FeatureCollection", "features": [ /* properties.feature_type required */ ] } }
  ],
  "rules": {
    "verified": [{ "rule_type": "min_green_space_pct", "value": 20,
                   "source": { "document": "Planning conditions", "page": 3, "text": "exact wording" } }],
    "unverified_count": 0,
    "conflicting_plot_areas_m2": []
  },
  "rates": [{ "quantity_type": "trees_added_count", "unit": "tree", "rate": 1500, "currency": "EGP",
              "price_date": "2026-10-01", "source": "Supplier quote 123" }],
  "settings": { "modules": null, "lst_downscale": false, "budget_amount": null, "budget_currency": null },
  "compare": { "baseline_id": "baseline", "alternative_ids": ["alt-1"], "criteria": null }
}
```

**Value sets:**
- `feature_type`: site_boundary, building, road, green_space, tree, parking, open_space, water, shade_structure,
  land_use_zone, unclassified.
- Optional feature properties: `height_m`, `floors`, `canopy_radius_m` (point trees), `name`, `land_use`.
- `rule_type`: max_building_coverage_pct, max_height_m, max_floors, min_setback_m, min_green_space_pct,
  min_open_space_pct, max_far, plot_area_m2, permitted_land_use, parking_requirement.
- `quantity_type`: green_space_added_m2, hard_surface_removed_m2, trees_added_count, shade_structure_added_m2,
  building_footprint_removed_m2, cool_paving_m2.
- Currency: ISO 4217. `XTS` marks test prices, and every report page is then labelled synthetic.

**Limits:** 6 designs, 5,000 features per design, and a bounded vertex count. Unknown fields are refused: the models
forbid extras. A complete example is in `examples/engine_request_sample.json`.

**Invalid input** raises `EngineInputError`. Its `.errors` is a list of `{"loc": [...], "msg": "..."}`. Map it to
HTTP 422 and show the messages. Nothing is analysed when the request is invalid.

## 4. Result — `AnalysisResult`

```jsonc
{
  "contract_version": "1.1", "engine_version": "…", "analysis_version": "…",
  "request_id": "your-id", "input_fingerprint": "16 hex", "generated_at": "ISO 8601",
  "usage_context": "non_commercial_evaluation",
  "status": "succeeded | partially_succeeded | failed",
  "designs": [ DesignResult, … ],       // same order as the request; one entry with design_id null for a site-only run
  "datasets": [ { "id", "source_id", "license", "attribution", "approval_label", … } ],
  "provider_requests": [ … ],           // one per outbound request or cache hit; secrets redacted
  "comparison": { "comparable", "rows", "choice", "tradeoffs", "hotspots", "costs", … } | null,
  "warnings": [ … ],
  "limitations": [ … ]                  // apply to every result of this build
}
```

**`DesignResult`** contains:
- `modules`: map of module → `{status, label, reason, warnings, limitations, details, provider_failures, shared_across_designs}`;
- `metrics`, `findings`, `recommendations`, `layers`, `objectives`, `warnings`;
- `hotspots`, `site_context` and `package` (added in 1.1).

| Object | Key fields |
|---|---|
| Metric | `id`, `metric_name`, `label`, `state`, `value`, `unit`, `reason`, `output_kind`, `condition` (existing / design), `method`, `source_dataset_ids`, `quality` |
| Finding | `id`, `classification`, `title`, `summary`, `severity` (high / moderate / low / info), `severity_rule`, `threshold`, `affected_area`, `geometry`, `evidence`, `sources`, `confidence`, `limitations`, `hotspot_ids` |
| Hotspot | `id`, `number` (priority: severity, then area), `types` (H1 sun-exposed hard surface, H3 shade deficit, H4 planning violation), `geometry` (null when `site_wide`), `area_m2`, `severity`, `severity_capped`, `likely_causes[]` (`code`, `text`, `evidence_ids`), `supporting_metrics[]` |
| Recommendation | `id`, `finding_id`, `hotspot_id`, `intervention_id` (I1–I7), `expected_direction` (direction only, never a predicted number), `options[]` (effect before → after, cost range or "price required", effect and cost confidence, roles: best_value / largest_benefit / cheapest_effective), `literature` |
| Layer | `id`, `module`, `name`, `output_kind`, `file` (relative to `output_dir`: PNG overlay in Web Mercator with WGS 84 `bounds`, or GeoJSON), `legend`, `meta.geotiff` (analysis-grade GeoTIFF, local UTM) |

### Site analysis (contract 1.2)

A request with **no designs** is a **site analysis** of the land as it is, for a plot before any design exists.
- The result has one entry in `designs`, with `design_id: null` and **`analysis_mode: "site"`**; every other entry
  has `analysis_mode: "design"`.
- The design-only modules (`urban_form`, `planning_compliance`, `hotspots`, `interventions`) have status `skipped`
  with **`site_mode: true`** and a reason saying a design plan is needed. They are not failures, so a complete site
  analysis has `status: "succeeded"`.
- Heat stress gives the UTCI in full sun and in shade (existing-land values) without any design.
- To show a site analysis, present the existing-land results, and invite the user to add a design for hotspots,
  options and costs.

### Optimised placement and the exact package (contract 1.3)

- Request setting **`optimised_placement`** (bool, default true). With it on, trees (I1) and shade structures (I2) are
  also placed where they shade the most of each hotspot, and measured like every option.
- Every option has **`placement`**: `grid` (the even generator) or `optimised`. An optimised option also has
  **`vs_grid_pct`**, the measured change against the evenly spaced option of the same intensity (null when there is
  none), and **`grid_quantity`**. Its `recipe.geometry` holds the placed trees or shade (GeoJSON, WGS 84), so applying it
  as a draft gives exactly the measured design.
- The **package** has `method`, `combinations_checked`, `sum_change_pct` and `greedy_comparison`
  (`option_ids`, `sum_change_pct`) next to the existing fields.
- `extract_plan` (S17): DXF circles carry `dxf_entity: "CIRCLE"` and `radius_m` in their source properties; a circle on an
  unrecognised layer comes back as `tree` with `classification_confidence: "low"` and `review_status: "needs_review"`;
  Arabic and US National CAD Standard layer names are recognised. Correction labels (`share_corrections`) belong to the
  prototype app's database, not to the engine.
- `extract_plan` may add `properties.suggestion` (`feature_type`, `probability`, `source: "shape_model"`, `model_version`,
  `reason`) to an unclassified polygon. It is a hint for the reviewer, never applied. **Currently switched off** (basis
  `shape_model.enabled`; see AI_EVALUATION.md, S14), so the field does not appear; handle it when present.
- Requests marked 1.0–1.2 are accepted unchanged.

### Rules the UI must follow

1. **Missing is never zero.** A metric has a value only when `state` is `available`. Otherwise `value` is null and
   `reason` says why. Never show a missing value as 0.
2. **Show `output_kind`** (observed, reanalysis, calculated, classified, modelled, user_provided), and the condition:
   *existing* land, or *proposed design*. Only design values differ between designs.
3. **Provisional thresholds.** When `threshold.status` is `provisional_not_approved` or `severity_capped` is true, label
   the finding as provisional. Its severity is capped at moderate.
4. **Regional climate findings have no geometry.** Never draw them on the site.
5. **Module outcomes.** A provider outage never raises; it shows up as a module `status` (`unavailable`, `blocked`,
   `failed`, …) with a `reason`. Show it, and show `partially_succeeded` runs as such.
6. **Licences.** Show every dataset's `attribution` (required by the licences) and its `approval_label`.
7. **Reproducibility.**
   - `input_fingerprint` is identical for identical inputs, ignoring `request_id`.
   - Results with a different `analysis_version` are out of date and must not be compared.
8. **No predictions.** The engine gives directions and measured geometric effects, never a predicted temperature or
   comfort change. Don't add one in the UI.

## 5. AI service (optional)

**Input.** The AI functions read a *run bundle*. Build it from a stored result with
`bundle_from_result(result, design_id=None)` (`None` means the baseline). The chat's compare tool reads
`comparison_from_result(result)`.

```python
from urbanova.ai import bundle_from_result, comparison_from_result, generate_insights, chat_turn

bundle = bundle_from_result(result, "baseline")
insights = generate_insights(bundle, ai_allowed=project.ai_enabled, local_only=not project.synthetic)
reply = chat_turn(bundle, question, history, ai_allowed=project.ai_enabled, local_only=not project.synthetic,
                  comparison=comparison_from_result(result))
```

**Outputs.** Every output carries `generated_by`, a `label` to show next to the text, and `based_on` (evidence ids:
metric, finding, hotspot, option or comparison ids from the result). Use those ids to link the text to the item on
screen.

| Function | Returns |
|---|---|
| `generate_insights` | `{blocks: {site_status, top_issues, attention_first, limitations, answers}, generated_by: "ai" \| "fallback", label, provider, model, reason, attempts, pack_hash}`. Each block is a list of claims `{text, claim_type, evidence_ids, code?}`. |
| `answer_question` | `{answer, claims, based_on, generated_by: "ai", …}`, or **`None`**: then show the automatic answer from `urbanova.explain.answer(question, bundle)`. |
| `chat_turn` | `{answer, generated_by: "ai" \| "fallback" \| "rule", label, claims, based_on, tool_calls, reason?, refusal?}`. `refusal` is `"prediction"` or `"read_only"`. |

**Chat history** is `[{"role": "user" | "assistant", "text": str}, …]` in order; only the last 6 turns are sent. You
store the conversation. The prototype's `chat_messages` table is a reference: `run_id`, `seq`, `role`, `text`,
`claims`, `based_on`, `tool_calls`, `generated_by`, `label`, `provider`, `model`, `reason`, `created_by`,
`created_at`.

**Guarantees:**
- Every AI answer has passed the grounding validator: each number appears in the cited evidence, and every cause comes
  from the hotspot's cause list. If validation fails twice, the deterministic automatic text is returned instead,
  labelled as such.
- The chat is read-only. Its tools are `list_hotspots`, `get_hotspot`, `get_metric` and `compare`, and they read only
  the given bundle. Change requests and temperature predictions are refused before any model call.
- **Data rule:**
  - since 10 Nov 2026 cloud models may receive real project data (`URBANOVA_AI_CLOUD_FOR_REAL_DATA` defaults to on);
  - with `URBANOVA_AI_CLOUD_FOR_REAL_DATA=0`, pass `local_only=True` for real (non-synthetic) projects: only a local model
    (Ollama) is used, and with none the automatic text is returned.
- `ai_allowed=False` never calls a model.
- Results are cached by (evidence hash, question, history, model, prompt version), so the same input gives the same
  text.

### 5a. What-if changes (S15, contract 1.3)

- **`urbanova.engine.propose_change(design, site, request, hotspots=None)`** applies one change to a copy of a design
  and returns `{"features", "request", "description", "changes"}`. Nothing is analysed or predicted; treat the result
  as a draft that a person approves before it is sent to `analyse()`.
- `request` = `{"action": "add_trees" | "add_shade" | "convert_paving" | "reduce_parking", "target": {"edge":
  "north|south|east|west", "depth_m": 2–100} | {"hotspot": N} | {"feature_ids": [...]} | {"site": true}, "amount": …}`;
  amount is the tree spacing in metres (4–20) or a share 0.1–1. Invalid requests raise `EngineInputError` with a plain
  message. A hotspot target needs `hotspots` from an earlier result for the same design.
- **Optional AI:** `urbanova.ai.change.parse(text, hotspot_numbers, local_only)` turns one sentence (English or Arabic)
  into such a request, or raises `ChangeParseError` with a reason. The model only translates; its output passes the
  same checks as a form, and the user should confirm the returned `description` before the change is applied.
  Evaluation: AI_EVALUATION.md (S15).

### 5b. Help assistant (S9)

A support chat available on every page. It knows the signed-in user (their stored role and goal), the page they are on,
the FAQ, the subscription plans and the user's own projects. It is read-only.

| Call | Purpose |
|---|---|
| `urbanova.ai.support.turn(user, text, history, page, project_id=None, ai_allowed=True)` | One reply: `{answer, generated_by: "ai" / "fallback" / "rule", label, links: [{label, href}], suggest_plan, tool_calls, reason?, refusal?, faq_ids?}` |
| `urbanova.ai.support.search_faq(query)`, `pages()`, `plans()` | The FAQ, page help and plans (`urbanova/config/support_faq.json`, `support_pages.json`, `plans.json`) |

- **User:** `user` is `{"id", "name", "email"}`. The tools read the user's projects through `project_members` only, so
  the assistant never sees another user's project. The prototype keeps `support_role` / `support_goal` on `users`.
- **Tools:** `get_me`, `list_my_projects`, `get_project`, `get_page_help`, `search_faq`, `list_plans`.
- **Page keys:** `login`, `projects`, `overview`, `inputs`, `rules`, `readiness`, `scenarios`, `analysis`, `results`,
  `compare`, `report`.
- **Links** in replies are in-app hrefs (`#/…`) only; anything else is dropped.
- **Projects with AI switched off** are shown to the model by name and run status only; their details stay out of the prompt.
- **Plans:** a plan with a null price is never quoted, and a reply containing a price is rejected while prices are
  unset. `suggest_plan` is a plan id or null.
- **No provider** (no key, over the budget or the per-user cap): the best FAQ match or the page help is returned,
  labelled `fallback`.
- **Prototype endpoints:**
  - `GET /support/faq?q=`, `GET /support/plans`, `GET /support/pages/{page}` (public);
  - `GET/PUT /support/profile`;
  - `GET /support/conversations`, `GET /support/conversations/{id}` (the user's own only);
  - `POST /support/messages` `{text, conversation_id?, page, project_id?, run_id?}` → 201 (the open project and run are used only when the user is a member).
- **Tables:** `support_conversations` (`id`, `user_id`, `title`, `created_at`, `updated_at`) and `support_messages`
  (`conversation_id`, `user_id`, `seq`, `role`, `text`, `page`, `links`, `tool_calls`, `suggest_plan`,
  `generated_by`, `provider`, `model`, `reason`, `created_at`).

**AI suggestions while importing** (planning rules from a PDF, feature types for CAD layer names) exist only in the
prototype app (`urbanova/ai/suggest.py`), because they read its database. They are not part of this contract yet.

## 6. Configuration (server environment only)

| Variable | Purpose | Default |
|---|---|---|
| `URBANOVA_DATA_DIR` | Provider cache (and the AI cache and budget state) | `./data` (source) or `~/.urbanova` (installed) |
| `URBANOVA_CONFIG_DIR` | Use a reviewed copy of the method configs | the copy inside the package |
| `URBANOVA_USAGE_CONTEXT` | `non_commercial_evaluation` or `commercial` (commercial refuses sources with unverified terms) | `non_commercial_evaluation` |
| `URBANOVA_OFFLINE` | `1` = no provider or AI calls | `0` |
| `OPEN_METEO_API_KEY` | Open-Meteo customer endpoint for commercial use | unset |
| `URBANOVA_HTTP_TIMEOUT_S`, `URBANOVA_HTTP_MAX_RETRIES` | HTTP client | 45, 3 |
| `URBANOVA_LLM_PROVIDERS` | AI provider order | `groq,openrouter,ollama` |
| `URBANOVA_LLM_<NAME>_BASE_URL`, `_MODEL` or `_MODELS` (a pool), `_API_KEY` | OpenAI-compatible endpoint per provider (no key for a local Ollama). In a pool, a rate-limited model hands over to the next at once | see `urbanova/ai/llm.py` |
| `URBANOVA_LLM_ENABLED`, `URBANOVA_LLM_TIMEOUT_S`, `URBANOVA_LLM_MAX_CALLS_PER_DAY` | AI switch, timeout, daily call budget | `1`, 30, 500 |
| `URBANOVA_AI_MAX_PER_USER_DAY` | AI requests per user per day for summaries, questions, chat, what-if and suggestions (S18); over it, automatic answers continue | 60 |
| `URBANOVA_LLM_MAX_OUTPUT_TOKENS` | Cap on one model reply (S18; reasoning models count their thinking) | 4096 |
| `URBANOVA_LLM_CACHE`, `URBANOVA_LLM_CACHE_TTL_H` | AI answer cache on or off, and how long an answer is kept (S20; per tenant in the service, swept every hour) | `on`, 24 |
| `URBANOVA_AI_CLOUD_FOR_REAL_DATA` | Allow cloud AI for real projects (`0` = local model only) | `1` |
| `URBANOVA_SUPPORT_PROVIDERS`, `URBANOVA_SUPPORT_GROQ_MODELS`, `URBANOVA_SUPPORT_MAX_PER_USER_DAY`, `URBANOVA_SUPPORT_MAX_CALLS_PER_DAY` | Help assistant provider order and Groq pool; AI answers per user per day; its own daily call budget | `groq`, see HANDOFF, 100, 1000 |

**AI usage and cost (S18):** every model call is logged in `provider_logs` with `tokens_in`, `tokens_out` and `purpose`
(insights, ask, chat, what_if, suggest_rules, suggest_layers, help_assistant). `scripts/ai_cost_report.py` turns them into
calls, tokens and the cost at stated paid prices per day, feature, model and active user. AI caches include the checker
version (`urbanova/ai/validate.py` `VERSION`), so a stricter checker never serves answers cached under an older one.

**Outbound hosts:**
- `archive-api.open-meteo.com` (and the customer host when a key is set);
- `power.larc.nasa.gov`;
- `overpass-api.de` (use your own instance in production);
- `planetarycomputer.microsoft.com` and `*.blob.core.windows.net`;
- the AI provider hosts, if AI is used.

## 7. Versioning

- `contract_version` follows major.minor: a breaking change raises the major number, an addition raises the minor.
  Requests marked 1.0 are still accepted; 1.1 only added result fields; 1.3 added the `optimised_placement` setting and option and package fields.
  2.0 (S20) added the service (Part A) and the optional `search` report on recommendations and the package; it removed nothing,
  so 1.x requests are accepted unchanged. It is a major version because the engine is now called as a service (ADR-003).
- Ignore result fields you don't know; new ones may appear in minor versions.
- `analysis_version` changes whenever a method changes. Store it with every result.
- The AI outputs carry `prompt_version` / `pack_hash` / `pack_version` for traceability. `pack_version` **ev-3**
  (found by the NC-01 end-to-end test) keeps the evidence sent to the AI within free-tier request limits: on a project
  with many hotspots, the lowest-priority ones are left out of the AI's evidence and summed up (count, total area, worst
  severity). The result itself is unchanged; only `pack_hash` and `pack_version` in AI answers differ. Nothing to change
  on the backend side.

## 8. Reference implementation

The prototype app (`urbanova/api.py`, `web/`) is a working example of every flow above. It uses FastAPI with SQLite,
and its endpoints are under `/api/v1`:

| Area | Endpoints |
|---|---|
| Projects | `POST/GET /projects`, `GET/PATCH /projects/{pid}`, `GET /projects/{pid}/project-dashboard` (S10: every important output on one page), `POST /projects/{pid}/confirm-location`, `/site-area-basis`, `/members`, `/readiness-check`, `GET /projects/{pid}/dashboard` |
| Inputs | `POST /projects/{pid}/uploads`, `GET /projects/{pid}/files`, `POST /files/{fid}/confirm-units`, `GET /projects/{pid}/features`, `PATCH /features/{fid}`, `GET/POST /projects/{pid}/rules`, `POST /rules/{rid}/decision`, `GET/POST /projects/{pid}/rates` |
| Scenarios | `GET/POST /projects/{pid}/scenarios`, `GET/PATCH /scenarios/{sid}`, `POST /scenarios/{sid}/import`, `/approve`, `/archive`, `POST /analysis-runs/{rid}/options/{oid}/draft`, `/package/draft` |
| Runs | `POST /projects/{pid}/analysis-runs`, `/analysis-runs/all-scenarios`, `GET /jobs/{jid}`, `GET /analysis-runs/{rid}` (+ `/metrics`, `/findings`, `/recommendations`, `/export`), `GET /layers/{lid}/data` |
| Compare and report | `POST/GET /projects/{pid}/scenario-comparisons`, `GET /scenario-comparisons/{cid}`, `POST /analysis-runs/{rid}/reports`, `GET /reports/{rpid}/download` |
| AI | `POST/GET /analysis-runs/{rid}/insights`, `POST /analysis-runs/{rid}/ask`, `GET/POST /analysis-runs/{rid}/chat`, `POST /files/{fid}/suggest-rules`, `/suggest-layers` |

It is a reference, not the integration target: its accounts, storage and UI are prototype-level.

## 9. Known limits that affect integration

- No real project has been validated yet (`docs/VALIDATION.md`), and commercial licensing is not cleared (decision C1).
- The chat evaluation of at least 30 questions is not yet complete on the free Groq tier
  ([CHAT_EVALUATION.md](CHAT_EVALUATION.md)). Every AI answer is still validated or replaced by the automatic text.
- The subscription plans are drafts without prices (`urbanova/config/plans.json`), and the FAQ needs a content review.
