# Database Schema (Phase 2 — `InitialCreate` on SQL Server)

Migrations: `InitialCreate` (Phase 2) + `AuthRefreshTokens` (Phase 3) +
`RecommendationPolygonIndex` (Phase 10) + `ConcurrencyGuards` (review fixes:
filtered unique `(ProjectId, InputHash)` where Succeeded; unique `(ProjectId, Version)`
on Reports) + `PrdV02_EvidenceAndQuantity` (PRD v0.2: `RecommendationRules` + seed,
`Recommendations.RecommendationRuleId`, `CostEstimates.QuantitySource`) +
`PrdV02_BackfillRuleLinks` (backfill of the new rule links) + `CompanyDirectory`
(global company directory: `Companies` table + `Users.CompanyId`) +
`CompanyRegistrationProfile` (PRD multi-step registration: `Companies` profile fields
+ `Users.Role`) + `EmailVerification` (VULN-004: `AspNetUsers.RequiresEmailVerification`
+ `EmailVerificationTokens`) + `RecommendationIdempotencyIndex` (unique filtered
`(AnalysisRunId, PolygonIndex)` — concurrent first-write guard) +
`AddAsyncAnalysisJobPersistence` (async analysis job persistence foundation:
`AnalysisJobs` + `AnalysisJobResults` — no worker, endpoint or pipeline adapter) +
`AddUserLinkedInProfile` (registration profile alignment: `Users.LinkedInUrl`
`nvarchar(500)` NULL, no index, no backfill) + `AddEmailOtpChallenges` (PR2 email OTP +
resend: the `EmailOtpChallenges` table only - no existing table altered) +
`AddPasswordResetTokens` (PR3 password recovery: the `PasswordResetTokens` table only - no
existing table altered, no data backfill) + `AddAnalysisJobSubmissionIdempotency` (PR2
durable analysis submission: the six `AnalysisJobs` request/idempotency columns and the
filtered unique active-key index — no other table changed) + `AddUserSettings`
(user preferences) + `AddAnalysisJobLeaseFoundation` (URB-JOB-006: four additive
`AnalysisJobs` lease/attempt columns plus the worker-claim index — no existing column,
row or index altered).
Tests migrate
`Urbanova_Test*` automatically; apply new migrations to existing databases with
`dotnet ef database update`.

## Tables

| Table | PK | FKs | Notes |
|---|---|---|---|
| `AspNetUsers` (+ Roles/Claims/Logins/Tokens/UserRoles) | `Id uniqueidentifier` | — | `UrbanovaIdentityUser : IdentityUser<Guid>` + `DisplayName`, `CreatedAt`; Identity-native `PhoneNumber` used by multi-step registration; `RequiresEmailVerification bit default 0` — wizard registrations cannot sign in until the emailed link or OTP is redeemed (VULN-004 / PR2) |
| `Users` | `Id` (= Identity id) | `CompanyId → SET NULL` | Domain profile mirror; `Email` unique, `Role` nullable profile job title (≤50, not an Identity role), `LinkedInUrl` nullable canonical HTTPS personal profile URL (≤500, display link only — ownership never verified; no index/unique/backfill) |
| `Companies` | `Id` | — | Global (no owner); `Name` idx (not unique), `Description`, registration profile: `CompanyType`, `CompanySize`, `Industry`, `Country`, `City`, `Address`, `Website` (all nullable) |
| `Projects` | `Id` | — | `OwnerId` idx, `(OwnerId, Name)` idx, `RowVersion`, `Status int` |
| `Sites` | `Id` | `ProjectId unique 1:1 CASCADE` | `BoundaryGeoJson nvarchar(max)`, `Crs` default `EPSG:4326` |
| `EngineeringFiles` | `Id` | `ProjectId RESTRICT` | `(ProjectId, HashSha256) unique` (SHA-256 hex `nchar(64)`), `ValidationStatus int`, JSON cols |
| `AnalysisRuns` | `Id` | `ProjectId RESTRICT`, `EngineeringFileId→SET NULL`, `ScenarioId→SET NULL` | `(ProjectId, InputHash)` idx, `InputHash nchar(64)`, `RowVersion`; `InputSnapshotJson` keys: `fileId`, `fileHash`, `geometryHash` (SHA-256 over CRS + rings), `format`, `parameters` (no persisted CRS) |
| `AnalysisResults` | `Id` | `AnalysisRunId unique 1:1 CASCADE` | `ValuesJson` + `ClassificationSummaryJson nvarchar(max)`, `IsEstimated` |
| `AnalysisJobs` | `Id` | `ProjectId RESTRICT` | Durable queued AI/Data pipeline job (PR-2); deliberately separate from `AnalysisRuns` (no `AnalysisRunId`): `RequestedByUserId` (submitting user — idempotency/audit only; read ownership stays `Project.OwnerId`), `Status int` (`AnalysisStatus`: `Queued`/`Running`/`Succeeded`/`Failed`), `RequestJson nvarchar(max)` (canonical Python `AnalysisRequestSchema` body, stored opaquely), `RequestHash nchar(64)` (lowercase SHA-256 over project + canonical payload + mode + clip), `PipelineMode int` (`AnalysisPipelineMode`: `Proxy`=0/`Satellite`=1), `ClipToBoundary bit`, `ActiveIdempotencyKey nchar(64) NULL` (SHA-256 of user + project + request hash while queued/running; null once terminal), `LeaseOwner uniqueidentifier NULL` (random per-process worker id), `LeaseExpiresAt datetimeoffset NULL` (database UTC lease deadline), `AttemptCount int NOT NULL DEFAULT 0`, `LastAttemptStartedAt datetimeoffset NULL`, `RowVersion`; indexes `IX_AnalysisJobs_ProjectId`, filtered unique `IX_AnalysisJobs_ActiveIdempotencyKey WHERE ActiveIdempotencyKey IS NOT NULL` (one active job per scope), and `IX_AnalysisJobs_WorkerClaim (Status, CreatedAt, Id) INCLUDE (LeaseExpiresAt) WHERE Status IN (0, 1) AND ActiveIdempotencyKey IS NOT NULL` (FIFO claim scan) |
| `AnalysisJobResults` | `JobId` (PK = FK) | `JobId → AnalysisJobs CASCADE` | Raw pipeline response payload, 1:0..1 per job: `PayloadJson nvarchar(max)` (opaque text — never parsed in Domain), `PayloadHash nchar(64)` SHA-256 hex, `SizeBytes bigint` (non-negative), `CreatedAt`; no parsed sections, zone geometry or `AnalysisResult` link |
| `Scenarios` | `Id` | `ProjectId RESTRICT`, `ParentScenarioId self RESTRICT`, `BaseAnalysisRunId→SET NULL` | `(ProjectId, Kind)` idx, `ParametersJson nvarchar(max)`, `RowVersion` |
| `Recommendations` | `Id` | `ProjectId RESTRICT`, `AnalysisRunId/ScenarioId/CostEstimateId→SET NULL`, `RecommendationRuleId→RESTRICT` | `EvidenceLevel int`, `Confidence nullable`, `PolygonIndex`; unique `(AnalysisRunId, PolygonIndex)` filtered where run not null (idempotent first-write guard) |
| `RecommendationRules` | `Id` | — | `Code unique`, Title/Description, `ScientificReferencesJson nvarchar(max)`, ImpactBasis, EngineName/Version, `IsActive`; seeded `HEAT-VEG-001`, `HEAT-PREVENT-001` |
| `CostEstimates` | `Id` | `ProjectId RESTRICT`, `RecommendationId/ScenarioId→SET NULL` | `Quantity/UnitPrice/Total decimal(18,4)`, `QuantitySource` default `UserProvided`, `Currency default USD` |
| `Reports` | `Id` | `ProjectId RESTRICT` | `Format int`, `ContentJson nvarchar(max)`, `PayloadHash nchar(64)` |
| `RefreshTokens` | `Id` | — | `UserId` idx, `TokenHash nchar(64) unique` (hash only, never plaintext), `ExpiresAt`, `RevokedAt`, `ReplacedByTokenHash` |
| `EmailVerificationTokens` | `Id` | — | `UserId` idx (no FK, mirrors `RefreshTokens`), `TokenHash nchar(64) unique` (SHA-256 only, never plaintext), `ExpiresAt` (24 h TTL), `ConsumedAt` (single-use, stamped atomically). PR2: link success invalidates the active OTP; OTP success consumes an outstanding link row (kept for audit) |
| `EmailOtpChallenges` | `Id` | — | PR2 OTP challenges: `UserId` (no FK, mirrors `EmailVerificationTokens`), `CodeHash nchar(64)` HMAC-SHA256 hex (never the 6-digit code), `ExpiresAt` (10 min TTL), `AttemptCount` default 0 (max 5 wrong attempts — the 5th invalidates), `ConsumedAt`/`InvalidatedAt` lifecycle stamps (mutually exclusive); `(UserId, CreatedAt)` idx for recent-issuance lookups + filtered unique `UserId WHERE ConsumedAt IS NULL AND InvalidatedAt IS NULL` (one active OTP per user; deliberately not time-based) |
| `PasswordResetTokens` | `Id` | - | PR3 password recovery: `UserId` (no FK, mirrors `EmailVerificationTokens`/`RefreshTokens`), `TokenHash nchar(64) unique` (lowercase SHA-256 hex only, never plaintext), `ExpiresAt` (30 min TTL), `ConsumedAt`/`InvalidatedAt` lifecycle stamps; `(UserId, CreatedAt)` idx for cooldown/rolling-hour accounting + filtered unique `UserId WHERE ConsumedAt IS NULL AND InvalidatedAt IS NULL` (one open reset token per user; deliberately not time-based). Migration is additive only |

All entities: `CreatedAt/UpdatedAt` (auto-stamped in `SaveChangesAsync`), `CreatedBy Guid?`.
Enums stored as `int`. Flexible payloads (`*Json`) are `nvarchar(max)` — everything
queryable (ownership, hashes, kinds, statuses) stays relational.

`AnalysisJobs` is the durable submission record: the endpoint persists the canonical request,
mode, clip flag and active idempotency key. URB-JOB-006 adds the persisted lease foundation:
a single atomic SQL Server statement claims eligible rows (database UTC; FIFO by
`CreatedAt`, `Id`) and stamps `LeaseOwner`, `LeaseExpiresAt`, `AttemptCount + 1` and
`LastAttemptStartedAt`. A row is eligible only when `ActiveIdempotencyKey IS NOT NULL` and it is
`Queued`, or `Running` with a null/expired lease. Legacy null-key rows and terminal jobs are never
claimed. Renewal and release fence on job id, `Running`, non-null active key, exact owner, exact
attempt count and a live lease. Terminal transitions clear the lease and active key together;
a graceful release returns the job to `Queued` and clears only the lease, preserving the attempt
count, last-attempt timestamp and active idempotency key.
The hosted worker is disabled by default and only claims/renews; it has no Pipeline adapter,
executor, retry policy, result production, terminal transition or generated-zone persistence, so
job execution remains unimplemented. The submission migration preserves legacy rows via
nullable-add → backfill → non-null: existing jobs are attributed to the project owner, receive
`RequestJson = '{}'` and the all-zero SHA-256 sentinel as `RequestHash`, `Proxy` mode, clip false
and a null active key (so they neither block nor satisfy a new submission).

## Delete policy

Only `Project→Site`, `AnalysisRun→Result` and `AnalysisJob→AnalysisJobResult` cascade.
Every other Project-child FK is
`RESTRICT`: deletes must proceed explicitly in dependency order, so a failed operation
can never silently destroy project data (PRD §19). `ProjectService.DeleteAsync` explicitly
deletes a project's `AnalysisJobs` (their results cascade at the database) before deleting
the `Projects` row; deleting an `AnalysisJobResult` never deletes its job. Verified by
`PersistenceTests.CanPersistFullAnalysisGraph` and
`AnalysisJobPersistenceTests`.
