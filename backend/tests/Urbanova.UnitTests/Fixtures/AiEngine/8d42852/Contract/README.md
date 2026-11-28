# AI Engine contract-compatibility fixtures (E2, pinned AI evidence baseline 8d42852)

Files copied **byte-for-byte** from the pinned read-only AI evidence repository
(`https://github.com/Urbanoova/urbanova-1.1`), full SHA `8d428521c5ef418e8e7f5d7bf8880efc2b057dd3`.
Source/destination SHA-256 hashes were verified equal at copy time (2026-11-25); the integrity
tests re-verify them against `manifest.json` on every run.

- `schemas/analysis_request.schema.json` — AI Contract 2.0 request schema (`AnalysisRequest`).
- `schemas/analysis_result.schema.json` — AI Contract 2.0 result schema (`AnalysisResult`).
- `schemas/service_openapi.json` — OpenAPI snapshot of the engine service (documented only; E2
  does not generate client code).
- `examples/service/analyse.request.sample_site.json` — positive upstream request fixture
  (job envelope wrapping the Contract 2.0 request); source of request-shape facts.
- `examples/service/analyse.response.sample_site.json` — positive upstream result fixture.
- `examples/service/analyse.request.nc01.json` — positive upstream request fixture (New Cairo NC-01).
- `examples/service/analyse.response.nc01.json` — positive upstream result fixture (NC-01).
- `examples/service/analyse.request.invalid.json` — **negative** fixture only (site latitude 95 is
  outside `[-90, 90]`); used to prove the invalid request is rejected.

See `manifest.json` for the full provenance record and hashes of every copied file.

These are upstream examples, **not real captures of a live service**, and are **not
schema-validated anywhere** (no JSON Schema packages run in this repository).
They are consumed by the E2 contract-compatibility tests through `AiContractFixtures.cs`; they
must not be used as production results and must not be edited manually.

The E1 fixture family (`Fixtures/AiEngine/8d42852/`) is separate: those files came from the
`/internal/health`, `/internal/ready`, 401/503 probes. The two families are never mixed.
