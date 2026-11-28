# Known Limitations (Phase 14 + PRD v0.2)

## By design (tracked in `assumptions.md`, awaiting validation)

- GeoJSON-only file support; single heat proxy metric in °C; temporary 30/35 bands.
- Configurable 3-parameter scenario catalog (keys, bands, cap all temporary);
  canonical key names still open; no recommendation confidence model.
- Placeholder price catalog (not market data); no regional/dynamic pricing.
- No currency conversion: project reports refuse a combined total across multiple
  currencies (Unavailable + reason, null total/currency); scenario comparison
  retains its existing mixed-currency refusal.
- JSON + HTML reports only (no PDF); owner-only auth (no roles).
- Planar CRS-unit areas (deg²), not square meters; all values estimated, none validated.
- Evidence-rule references are MVP placeholders; quantity derivation covers m²
  area-based interventions only.
- Recommendation feasibility is heuristic (intervention magnitude only — not cost,
  constructability, or validation); comparison feasibility is not calculated.
  Cost, price availability, or a lower total never imply higher feasibility;
  the final assessment remains the engineer's responsibility.
- Derived quantities use spherical-earth areas (~0.3% off the WGS84 ellipsoid);
  non-EPSG:4326 geometries and sub-centimeter rounded areas are rejected, not stored.
- Reports are reference-only for spatial identity: no embedded coordinates, rings,
  GeoJSON, images, or maps — only run/file/hash references plus retrieval metadata.
  Source file identity survives deletion as historical snapshot data while the live
  file link nulls; recommendation context exists with count 0 for evaluated-empty runs.
  Live geometry resolution needs the source file; deleted sources break retrieval
  (404) while stored report numbers stay immutable. Geometry CRS is not persisted
  per run, and `GeometryResponse` exposes no comparable hash.

## Engineering gaps (future work, not PRD blockers)

- Artifact storage foundation (B5) provides contracts, local filesystem persistence, metadata
  records/references and lifecycle hooks. Artifact metadata is not yet persisted in SQL (no B5
  migration); the S3-compatible adapter is scaffolding and `Provider=S3` fails closed until
  implemented. No engine/worker/AI behavior consumes artifacts yet. The default retention,
  deletion and audit hooks are inert until explicitly replaced. Local-path containment is lexical:
  symbolic links and NTFS junctions under the root are not resolved or blocked, the artifact root
  must be writable only by the application/operating identity, and process termination can leave
  stale temporary files. Backup/restore, quotas, symlink/junction resolution and temporary-file
  sweeping remain operational follow-ups.
- Legacy file validation/analysis is synchronous (no progress polling); durable analysis jobs have only a disabled-by-default claim/lease coordinator, not an executor.
- No file antivirus scan, Serilog console sink only.
- No refresh-token reuse detection beyond rotation (replay returns 401; no theft alarm).
- `RefreshTokens`, verification/OTP/password-reset rows and stored files are never garbage-collected (no retention job).
- Email delivery (verification link/OTP, resend and password reset) is in-process and best-effort: no outbox, retry or delivery-status tracking; a lost message can be re-requested but a silent transport failure is not surfaced to the caller. Verification and password-reset emails are English-only MVP templates (no localization framework).
- Password reset revokes every active refresh token but existing access JWTs are not `SecurityStamp`/version-checked; a pre-reset JWT can remain valid until its current ~30-minute expiry. There is no password history/reuse prevention, MFA step-up, OTP/SMS reset, cleanup job or distributed rate limiter.
- The forgot/reset per-IP limits are in-memory and use `RemoteIpAddress` only (no forwarded-header trust or distributed store); the reset link's frontend fragment URL must be configured per deployment and is intentionally not committed as a production URL.
- `README.md` still lists pre-PR2/pre-PR3 Auth routes and does not describe forgot/reset password. It is deliberately left unchanged by PR3 and reported as a deferred docs update.
- Integration tests require LocalDB (`MSSQLLocalDB`) + ~9 min runtime on the reference machine; no Testcontainers profile yet.
- Single analysis engine registered (no multi-engine dispatch); single-level scenario inheritance.
- Comparison requires identical polygon counts; reports always use the latest run.
- `PUT /api/projects/{id}` replaces site fields wholesale when `site` is provided.
- Landing Page (frontend/) scope: no revoke endpoint, so **Log out** clears the stored
  token pair client-side only (the rotated refresh token stays valid until it expires or
  is reused); no public content endpoints, so features/testimonials/statistics remain
  static copy; account creation uses `POST /api/auth/register` (immediate tokens) instead
  of the `/api/auth/register-with-company` wizard + email verification.
- Dependency audit clean: EF Core packages serviced to 10.0.12; `System.Security.Cryptography.Xml`/`Pkcs` pinned to 10.0.13 (2026-10 servicing — fixes the High-severity DoS advisories CVE-2026-84008/70162/96958/96959/96960); NuGet Audit reports no vulnerable packages from configured sources.

## AI pipeline integration (PR1 alignment + PR2 durable submission + URB-JOB-006 foundation)

- `POST /api/v1/analysis/run` now persists a durable `queued` `AnalysisJob` and answers 202 with
  `job_id`/status/result URLs. Nothing executes it: there is no transport, Pipeline adapter,
  queue consumer, execution retry loop, credential handling or result production. The optional
  `AnalysisJobWorker` (disabled by default) can claim and renew leases only; with the default
  configuration every accepted job remains `queued`, and its result route answers
  `409 ANALYSIS_NOT_READY`.
- When enabled, the worker moves eligible jobs to `running` and holds a database-fenced lease
  (`LeaseOwner`, `LeaseExpiresAt`, `AttemptCount`, `LastAttemptStartedAt`). It never writes a
  result, never advances a job to `succeeded`/`failed`, and does not renew a lease in the same
  cycle that claimed it. Releasing a live lease returns the job to `queued` (attempt history and
  the active idempotency key are preserved); graceful shutdown does this with an independent
  ~5 s budget, while a crashed process relies on lease expiry for stale recovery. The worker is
  a coordination foundation only, not pipeline execution.
- The submitted request is mapped to the Python `AnalysisRequestSchema` body and stored
  canonically (`RequestJson`) with a versioned SHA-256 request hash, pipeline mode and clip flag.
  Idempotency is scoped to submitting user + project + request hash: a replay reuses only a
  `queued`/`running` job, while terminal jobs are never reused. A filtered unique index enforces
  this in SQL Server; there is no process-local coordination.
- Legacy `AnalysisJobs` rows created before this PR are backfilled to the project owner with
  `RequestJson = '{}'`, the all-zero SHA-256 sentinel, `Proxy` mode, clip false and no active
  idempotency key. They are preserved for their existing status/message history but carry no
  real request payload.
- The public `clip_to_boundary` flag is validated, stored on the job and carried on the internal
  invocation envelope, but the current Python runner hardcodes `clip_to_boundary=False`; a `true`
  value cannot yet be honored. The Python body has no such member, so it is never silently
  serialized.
- The Python runner reads `hotspot_percentile`/`hotspot_min_tri` from its environment settings
  rather than the mapped request `config`. The Backend sends the validated values, but AI/Data
  must wire the runner to consume them before they take effect.
- `include_satellite_pixels` is a separate Python runner argument, not an `AnalysisRequestSchema`
  member. The Backend derives it from the server-owned `AiPipeline:Mode`; clients cannot select it.
- The project label sent as `project_name` falls back to `Project-{projectId:D}` because the
  current read-side query surface does not return `Project.Name`. The Python result envelope also
  uses `project_name` as its `project_id`.
- The documented `analysis_year` default is the current UTC year, while the accepted range ends at
  2030. After 2030, an omitted year would materialize outside the Python range; the Backend does
  not clamp or invent a value. This is tracked in `AI_PIPELINE_OPEN_QUESTIONS.md`.
- `data_confidence_override` remains null-only; no HIGH/MEDIUM/LOW override is forwarded.
- No pipeline credentials are stored in `AiPipeline` options or exposed through any DTO. Credential
  ownership and transport authentication remain open integration questions.
