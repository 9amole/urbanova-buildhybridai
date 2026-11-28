# AI S20 final baseline (df668dd)

Pinned evidence record for the **final S20 authoritative AI baseline**. This document adds
evidence only: it changes no production code, runtime configuration, Worker, persistence,
artifact ingestion or deployment.

## Identity

| Item | Value |
|---|---|
| AI repository / branch | `https://github.com/Urbanoova/urbanova-1.1`, `main` |
| Authoritative AI SHA (contract and evidence) | `df668ddfa1939705890c342ddf5a281d05b495d7` |
| Handover contract version | `2.0` (final for S20) |
| Published image tag | `ghcr.io/urbanoova/urbanova-engine:sha-bf47420` |
| Image source SHA | `bf474200f9f8937629e0c0698f4c877fb82b258a` |
| Historical implementation baseline (unchanged) | `8d428521c5ef418e8e7f5d7bf8880efc2b057dd3` |

## Why the image source is compatible with the final tree

The image was built from `bf47420`, which is an ancestor of `df668dd`. Everything committed
between them is documentation only:

```
git log --oneline bf47420..df668dd
df668dd docs: hand-over for the backend team, in English, for image sha-bf47420
c2adca0 docs: NC-01 end to end through the published container (e2e #1, 80/80)

git diff --name-only bf47420..df668dd
case_studies/new_cairo_nc01/CASE_STUDY.md
docs/INTEGRATION_CONTRACT.md
docs/VERIFICATION.md
docs/integration/HANDOVER_S20.md
```

No Python source, schema or example file differs between the image source and `df668dd`, so the
executable AI tree represented by `sha-bf47420` is the final handover tree.

## Route status (high level)

Ten routes are live in the published image: the unauthenticated liveness route
`GET /internal/health`, the key-protected readiness route `GET /internal/ready`, and eight work
routes under `/internal/v2`: `analyse`, `extract-plan`, `extract-rules`, `ai/insights`, `ai/ask`,
`ai/chat`, `ai/what-if` and `report` (PDF/HTML in English and Arabic). Contract 2.0 is final for
S20.

This .NET increment does not call any work route; E1 still only probes health and readiness. The
route status above is grounded in the handover, the committed OpenAPI snapshot and CI, **not** in
a container run from this repository: the image was not pulled or started locally, and container
evidence remains a separate future gate.

## Contract drift, 8d42852 → df668dd

Verified by comparing the committed blobs at both SHAs:

| File | Change |
|---|---|
| `schemas/analysis_request.schema.json` | none (byte-identical) |
| `schemas/analysis_result.schema.json` | description-only: `SearchReport.mode` "capped" also covers a stop by the analysis time budget |
| `schemas/service_openapi.json` | additive: `pages_not_read` on the extract-rules response; report request now requires `request` (`AnalysisRequest`) and accepts optional `insights`; same `mode` description update |
| `examples/service/analyse.*` (sample site, NC-01, invalid) | none (byte-identical) |
| `examples/service/health.json`, `error.401.json`, `error.503.json` | none (byte-identical) |
| `examples/service/ready.json` | adds the `filestore` dependency check |

No field was removed or renamed and no enum was narrowed: the drift is additive and
documentation-level, so code written against the historical `8d42852` baseline still applies.

## Independently executed verification

The AI Python suite was run in the final verification clone, detached at `df668dd`, clean tracked
tree, Python 3.11.9 / pytest 9.1.1:

- focused selection: **173 passed, 2 skipped**;
- full suite: **624 collected, 620 passed, 4 skipped, 0 failed**.

The handover's earlier "623 tests" wording was not reproduced and was not forced: the observed
counts are 624 collected = 620 passed + 4 skipped + 0 failed. No tracked AI source file changed
during the run.

The suite contains exactly four configured skip sites, matching the four skips:

| Test | Reason |
|---|---|
| `tests/test_service_extract.py::test_a_scanned_document_is_read_by_ocr` | Tesseract OCR is not installed on the verification host (the container provides it) |
| `tests/test_ci_scripts.py::test_workflow_is_valid_yaml_with_the_planned_jobs` | PyYAML is not installed (`pytest.importorskip("yaml")`) |
| `tests/test_stage_s13.py::test_real_tesseract_reads_an_english_scan` | Tesseract with Arabic and English data is not installed |
| `tests/test_stage_s20_step2.py::test_the_shipped_model_matches_its_card_where_installed` | Model weights are not committed to the repository |

The two focused skips are the first two rows (the focused selection covers the service, contract,
AI retry/budget, interventions and CI-script tests).

## Fixtures and portable hashing

The closed fixture set is
`backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/df668dd` (19 files: three schemas, the five
analyse fixtures, the health/ready/401/503 examples, and the extract-plan, extract-rules, AI
insights and report examples). Bytes were taken from the verified final clone's **committed tree**
at `df668dd` (`git cat-file blob`), not from handoff prose, and were cross-checked against the
clone's working-tree content after CRLF→LF collapse.

Each hash is SHA-256 over the exact committed bytes: LF (`0x0A`) line endings and no
carriage-return (`0x0D`) byte. The directory is marked `-text` in the repository `.gitattributes`,
so Git performs no line-ending conversion there and the bytes are identical on Windows and Linux.
The AI clone's Windows working tree checks the same blobs out with CRLF; those CRLF bytes are not
the pinned form. `AiS20FinalBaselineFixtureIntegrityTests` recomputes every hash and byte length
and enforces the closed inventory.

## Boundaries of this increment

- No `backend/src/**`, migration, `appsettings*.json`, `docker-compose.yml`, `deploy/**`,
  `frontend/**`, `.github/workflows/**`, public API contract, `AnalysisJob` Worker, E3 client,
  E4 normalizer, B5 storage or legacy Workflow file was changed.
- No Docker command, image pull, container start or live AI call was performed.
- The protected historical AI checkout and the final AI clone are read-only and unchanged.
- Nothing was staged, committed, pushed or opened as a pull request.

See `AI_ENGINE_SERVICE_E1_BASELINE.md` and `AI_CONTRACT_2_0_E2.md` for the historical
implementation baseline, which remains `8d42852` and keeps its own fixture sets.

For the E1–E4 compatibility verdict and the all-route integration status at this baseline, see
`AI_S20_E1_E4_COMPATIBILITY.md`.
