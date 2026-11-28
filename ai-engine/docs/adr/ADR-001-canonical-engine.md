# ADR-001: The Python engine is the only analysis engine

**Status:** Accepted, 23 Nov 2026, by the CTO.

## Context

Three implementations of URBANOVA's analysis exist:

1. **The Python engine**: this repository, `Urbanoova/urbanova-1.1` (local folder `urbanova-phase1`), contract 1.3. It has
   hotspots H1/H3/H4, measured options, costs from verified rates, Arabic reports, AI text checked against the results,
   428 tests and the validation recorded in `docs/VALIDATION.md` and `docs/AI_EVALUATION.md`.
2. **The backend's own analysis**: phases 5–12 of `AbdulrahmanTawhed/Urbanova`, with a single heat proxy, areas in
   square degrees and a placeholder price catalogue (its `known-limitations.md`).
3. **The old pipeline contract**: the backend's job path maps requests to the old engine's `AnalysisRequestSchema`
   (schema 2.0, pipeline 4.0, `hotspot_min_tri`, `cloud_cover_max`). The current engine does not accept that format,
   so these jobs never run.

Three implementations can give a user three different answers for the same site, and each must be maintained.

## Decision

The Python engine in `Urbanoova/urbanova-1.1` is the only place where analysis, plan import, rule extraction, reports and
AI text are produced. No analysis logic is written in C# or in the React app.

## Consequences

- **Backend:** the job path is re-pointed to the engine's `AnalysisRequest` (work brief B3). The native analysis code
  (phases 5–12) and the old pipeline mapping are retired: flagged off, watched, then deleted (work brief "What we remove").
- **Frontend:** every number shown comes from an engine result, labelled as the result labels it (measured, modelled,
  unavailable).
- **Engine:** becomes a service with a versioned contract (ADR-003); method changes are signed off by the CTO.
- The backend's open science questions (OD-SCI-001, -002, -004) are answered by the engine's documents (ADR-005).

## Options considered

- **Keep the backend's native analysis and drop the engine:** rejected. It is less complete (no shade, no hotspot
  causes, no costs from rates) and not validated.
- **Run both and let users choose:** rejected. Two answers for one site undermines trust and doubles the work.
