# AI Engine service fixtures (E1, pinned AI evidence baseline 8d42852)

Four files copied **byte-for-byte** from the pinned read-only AI evidence repository
(`https://github.com/Urbanoova/urbanova-1.1`), full SHA `8d428521c5ef418e8e7f5d7bf8880efc2b057dd3`.
Source/destination SHA-256 hashes were verified equal at copy time (2026-11-25). See
`manifest.json` for the full provenance record and hashes.

- `health.json` — example `/internal/health` payload (upstream `HealthResponse` shape).
- `ready.json` — example `/internal/ready` 200 payload (upstream `ReadyResponse` shape).
- `error.401.json` — upstream `401` `ErrorBody` snapshot.
- `error.503.json` — upstream `503 not_ready` `ErrorBody` snapshot.

These are upstream examples, **not real captures of a live service**, and are
**not schema-validated anywhere** (no JSON Schema packages run in this repository).
They are consumed by the `Urbanova.UnitTests` client probe tests (`AiEngineHttpProbeClient`)
through `AiEngineFixtures.cs`; they must not be used as production results.
