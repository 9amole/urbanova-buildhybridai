# Architecture decision records

Short records of decisions that are hard to undo. Each says what was decided, why, and what it changes for each team.
Format: context, decision, consequences, options considered (Michael Nygard's format). A decision is changed only by a
new record that replaces it, never by editing an accepted one.

| ADR | Decision | Status |
|---|---|---|
| [ADR-001](ADR-001-canonical-engine.md) | The Python engine (`Urbanoova/urbanova-1.1`) is the only analysis engine | Accepted, 23 Nov 2026 |
| [ADR-002](ADR-002-system-of-record.md) | SQL Server, through the .NET backend, is the only system of record | Accepted, 23 Nov 2026 |
| [ADR-003](ADR-003-backend-calls-engine.md) | The backend's job worker calls the engine as a private internal service | Accepted, 23 Nov 2026 |
| [ADR-008](ADR-008-repositories.md) | All code lives in the `Urbanoova` GitHub organisation | Accepted, 23 Nov 2026 |
| ADR-004 | Where results and files are stored | To decide |
| ADR-005 | The engine's method documents are the science of record | To decide |
| ADR-006 | Which upload formats are accepted | To decide |
| ADR-007 | Hosting | To decide |
| ADR-009 | Cloud AI for client documents | To decide |
| ADR-010 | What is in Release 1 | To decide |

Decided by the CTO (project lead).

**Implemented:** ADR-003 by stage S20. The engine runs as a private service in the image
`ghcr.io/urbanoova/urbanova-engine:sha-3073873` (see `docs/VERIFICATION.md`, S20). Its status stays Accepted.

**Open, and what each now blocks:**
- **ADR-004 (files):** `S3FileStore` is built and tested; the bucket and provider are not chosen.
- **ADR-007 (hosting):** where the container runs, the private network between the worker and the engine, and retiring
  the old VM. This blocks a deployment that clients can reach.
- **ADR-009 (cloud AI for client documents):** the engine already supports `local_only` per tenant. The decision is
  whether it is the default.
