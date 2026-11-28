# Synthetic pipeline response fixtures (PR-1)

These files are **synthetic, contract-derived test fixtures** for the approved AI/Data pipeline
response contract (schema `2.0`, pipeline `4.0`; see `backend/docs/BACKEND_API_SPEC.md`).

- They are **not real pipeline output**, are **not approved by AI/Data yet**, and must never be
  used as production results, exposed through the API, or shipped in production configuration.
- They are consumed only by the test projects (`Urbanova.UnitTests` via `PipelineFixtures`, and
  `Urbanova.IntegrationTests`, which links the files test-only to seed stored result payloads).
  There is no runtime fixture client and no fixture code in production projects.
- Values (zones, coordinates, costs, impact estimates, scenario numbers) are illustrative and
  chosen only to be internally consistent with the implemented validations; they encode no
  methodology and no engineering or planning recommendation. Full methodology, disclaimer and
  intervention-catalog texts are pending AI/Data.
- Files use strict JSON (no comments, no JSONC, no ellipses, no trailing commas).
- Site identity is deliberately synthetic (`SITE-SYNTH-001`, zones `Z-01`..`Z-06`).

| File | Purpose | Expected outcome |
| --- | --- | --- |
| `pipeline-response.synthetic.valid-high.json` | Complete, internally consistent response (HIGH confidence) | Deserializes; passes validation |
| `pipeline-response.synthetic.valid-low.json` | Same payload with documented `LOW` data confidence | Passes validation (LOW is a documented valid value) |
| `pipeline-response.synthetic.boundary-scores.json` | Zones exactly on the documented 0.35 / 0.60 band boundaries | Passes; condition classes are not reinterpreted |
| `pipeline-response.synthetic.unknown-additive-fields.json` | Adds unknown members at root / section / variable-entry level | Passes; additive members are captured and ignored by validation |
| `pipeline-response.synthetic.missing-section.json` | Omits `expected_impact` | Fails: `PIPELINE_SECTION_MISSING` for `expected_impact` |
| `pipeline-response.synthetic.invalid-zone-reference.json` | References zone `Z-99` from `recommendations` | Fails: `PIPELINE_UNKNOWN_REFERENCE` |
| `pipeline-response.synthetic.invalid-classification-total.json` | Class counts sum to 7 while `total_zones` is 6 | Fails: `PIPELINE_TOTAL_MISMATCH` |
| `pipeline-response.synthetic.unsupported-schema-version.json` | `_schema.version` = `9.9` | Fails: `PIPELINE_SCHEMA_VERSION_UNSUPPORTED` |
| `pipeline-request.synthetic.proxy.json` | Exact sanitized Python `AnalysisRequestSchema` body for a synthetic Proxy-mode request | Matches the pure mapper output; contains no credentials, paths, job/output fields, `clip_to_boundary`, `data_confidence_override` or `include_satellite_pixels` |

Derived fixtures are single-defect copies of the valid fixture. Additional defect cases
(duplicate zone id, invalid TRI, invalid percentages, invalid costs, unknown enum, zero ROI
denominator, weight mismatch, ...) are produced in tests by mutating the valid fixture in memory,
so the fixture set stays minimal.

Fixture review is **pending AI/Data**; do not treat these files as a contract blessing.
