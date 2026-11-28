# AI S20 final baseline fixtures (df668dd)

Closed, byte-for-byte fixture set for the **final S20 authoritative AI baseline**:

- AI repository: `https://github.com/Urbanoova/urbanova-1.1`, branch `main`
- Full AI SHA: `df668ddfa1939705890c342ddf5a281d05b495d7`
- Handover contract version: `2.0`
- Published image tag: `ghcr.io/urbanoova/urbanova-engine:sha-bf47420`
- Image source SHA: `bf474200f9f8937629e0c0698f4c877fb82b258a`

The bytes were taken from the verified final AI clone's **committed tree** at `df668dd`
(`git cat-file blob`), not from handoff prose, and were checked to equal the clone's
working-tree content after CRLF→LF collapse. See `manifest.json` for the per-file
SHA-256, byte length, kind and purpose, and for the verification counts.

## Portable hashing rule

Each hash is SHA-256 over the exact committed bytes: LF (`0x0A`) line endings, no
carriage-return (`0x0D`) bytes. This directory is marked `-text` in the repository
`.gitattributes`, so Git performs no line-ending conversion here and the bytes are
identical on Windows and Linux. The AI clone's Windows working tree checks the same
blobs out with CRLF; those CRLF bytes are **not** the pinned form.

`AiS20FinalBaselineFixtureIntegrityTests` recomputes every hash and byte length from the
files copied into the test output directory and fails on any edit, re-copy or line-ending
conversion.

## Inventory (19 files)

- `schemas/` — `analysis_request.schema.json`, `analysis_result.schema.json`,
  `service_openapi.json` (Contract 2.0 machine-readable contract).
- `examples/service/` — analyse request/response for the sample site and NC-01, the
  negative analyse request, the health/ready/401/503 probe and error examples, and the
  final live-route examples for extract-plan, extract-rules, AI insights and report
  (English and Arabic request/response).

The set is deliberately closed. It is not the whole upstream `examples/service`
directory: the large AI request packs (`ai_ask.*`, `ai_chat.*`, `ai_insights.request.json`,
`ai_what_if.*`) and the remaining error examples are out of this baseline pin.

These are upstream examples, **not real captures of a live service**, and they are not
schema-validated at runtime. They must not be edited by hand and must not be used as
production results.

The historical E1 (`Fixtures/AiEngine/8d42852/`) and E2
(`Fixtures/AiEngine/8d42852/Contract/`) baselines are separate and remain untouched.
