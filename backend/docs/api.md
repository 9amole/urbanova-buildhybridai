# URBANOVA API Reference (Phase 14)

Base URL local: `http://localhost:5202`. Interactive docs (Development):
`/swagger` (Swagger UI), machine-readable `/swagger/v1/swagger.json` (covered by `ApiDocsTests`).

Auth: JWT Bearer (`Authorization: Bearer <accessToken>`). Fallback policy requires
authentication on every endpoint except: `POST /api/auth/*`, `/health/*`,
`/api/system/info`, `/swagger/*`, `/`. Errors are RFC 7807
`ProblemDetails` with `code` + `traceId` extensions.

## Conventions

- Request/response bodies are DTOs (EF entities never exposed).
- Ownership: id-scoped reads return 404 missing / 403 not-owned; lists are owner-scoped.
- Pagination: `?page=1&pageSize=20` (max 100) → `{items, page, pageSize, totalCount, totalPages}`.
- Concurrency: PUT bodies carry `rowVersion` (base64) from a prior GET; stale → 409.

## Auth

| Method | Route | Auth | Success | Errors |
|---|---|---|---|---|
| POST | `/api/auth/register` `{email, password≥8, displayName?, companyId?}` | anon, 10/min/IP | 201 AuthResponse (new, company echoed) / 202 neutral (existing email, enumeration-safe, no tokens) | 400 validation incl. unknown companyId, 429 |
| POST | `/api/auth/register-with-company` `{fullName, email, password≥8, confirmPassword, phoneNumber?, role, linkedIn?, company{name, companyType, companySize, industry, country, city, address?, website?}}` | anon, 10/min/IP | 202 neutral — the ONLY success shape: byte-identical body whether the email is new (account + company + `CompanyId` link + first OTP created atomically, pending email verification) or already registered (nothing persisted); never returns tokens/session — redeem the emailed link via `/api/auth/verify-email` or the 6-digit code via `/api/auth/verify-email/otp`, then sign in via `/api/auth/login` | 400 validation incl. unknown role/company values, password confirmation mismatch, invalid/non-LinkedIn profile URL, weak password (checked before the email lookup, identical for new/existing emails) & bad website URL, 429 |
| POST | `/api/auth/login` `{email, password}` | anon, 10/min/IP; 5 failures → 15 min lockout | 200 AuthResponse | 401 INVALID_CREDENTIALS (also for accounts pending email verification — identical body), 423 ACCOUNT_LOCKED, 429 |
| POST | `/api/auth/verify-email` `{token}` | anon (no rate limit — 256-bit single-use token) | 200 `{message}` — account activated and any active OTP invalidated; no tokens issued, sign in via `/login` | 400 VERIFICATION_INVALID (one identical body for unknown, expired, already-used tokens and accounts already verified via OTP), 400 validation |
| POST | `/api/auth/verify-email/otp` `{email, code}` | anon, 10/min/IP (`auth-verify-otp`) | 200 `{"message":"Email verified. You can now sign in."}` — account activated and any outstanding link consumed; no tokens issued | 400 VERIFICATION_INVALID (one identical body for wrong, expired, consumed, superseded, attempt-exhausted, unknown-email and already-verified), 400 validation, 429 |
| POST | `/api/auth/resend-verification` `{email}` | anon, 5/hour/IP (`auth-resend-verification`) | 202 neutral `{"message":"If this account requires verification, a new code has been sent."}` — byte-identical for pending, unknown and already-verified emails; one new OTP is minted only for an eligible pending account | 400 validation, 429 |
| POST | `/api/auth/forgot-password` `{email}` | anon, 5/hour/IP (`auth-forgot-password`) | 202 neutral `{"message":"If an account exists for this email, a password reset link has been sent."}` - byte-identical for unknown, pending-verification, verified, locked, cooling-down, hourly-limit and deleted-account states; only an allowed issuance writes one hash-only row and queues one email | 400 validation, 429 |
| POST | `/api/auth/reset-password` `{token, newPassword, confirmPassword}` | anon, 10/min/IP (`auth-reset-password`) | 200 `{"message":"Your password has been reset. You can now sign in."}` - password hash and `SecurityStamp` updated; consumed token, all other open reset tokens and every active refresh token are retired atomically; no access token, refresh token or session is issued | 400 `application/json` RESET_INVALID (one generic body for unknown, expired, consumed, invalidated, superseded, deleted-account and losing-concurrency tokens), 400 `application/problem+json` VALIDATION_FAILED (request shape or configured Identity password policy, checked before token lookup), 429 |
| POST | `/api/auth/refresh` `{refreshToken}` | anon, 30/min/IP | 200 AuthResponse (rotated; replay → 401) | 401 INVALID_REFRESH_TOKEN, 429 |
| GET | `/api/auth/me` | JWT | 200 CurrentUser `{userId, email, displayName, company?, role?, phoneNumber?, linkedIn?}` | 401 |

`AuthResponse = {accessToken, refreshToken, expiresAtUtc, userId, email}`.

`role` offered ∈ {Architect, Site Engineer, Project Manager, Sustainability Specialist,
Consultant, Developer, Other}; `companyType` offered ∈ {Consulting Office, Engineering Firm,
Architecture Firm, Real Estate Developer, Urban Planning Firm, Sustainability Consulting,
Other}; `companySize` ∈ {1-10, 11-50, 51-200, 200+}; `industry` offered ∈ {Construction,
Real Estate, Urban Planning, Environmental Services, Architecture, Other}. Legacy values
remain accepted (never offered, never remapped): role `Engineer`, industry
`Architecture & Engineering`. Allowed values match case-insensitively and are stored in
canonical display form.
`role` is a profile job title — NOT an authorization role; access control stays owner-only.
`fullName` maps to the user's `displayName`; `phoneNumber` maps to the Identity
`PhoneNumber`. `country`/`city` are required; `address`/`website`/`phoneNumber`/`linkedIn`
optional. `confirmPassword` is required and must match `password` exactly (whitespace
counts); it is write-only — never persisted, returned or logged — and is validated before
any email lookup, hashing or transaction. `linkedIn` accepts only HTTPS LinkedIn personal
profile URLs (`linkedin.com` or a subdomain, path `/in/<profile>`, no
query/fragment/credentials/port, ≤500 chars after trim); the stored value is the canonical
form (lowercase scheme/host, no trailing slash) and `GET /api/auth/me` returns it as
`linkedIn?` (null when absent).
Validation failures answer `application/problem+json` with `code = VALIDATION_FAILED`,
`traceId`, `instance` and per-field `errors`; rejected values (including passwords and the
OTP `code`) never echo back. This envelope covers both FluentValidation failures and
automatic missing-required-field/model-binding failures on all nine Auth POST routes.
Successful legacy `/api/auth/register` registration and its neutral duplicate-email response
are unchanged; only its validation failures now use the aligned envelope. The generated
OpenAPI documents this 400 response for all nine Auth POST routes, marks `confirmPassword`
(and the password-reset `token`/`newPassword`/`confirmPassword` fields) as required,
non-nullable and `writeOnly: true`, and uses only fake `example.com` addresses, placeholder
codes and a non-usable placeholder reset token in the request examples.
Registration-with-company is atomic (account + company + link + first OTP challenge, or
nothing) and token-less: it answers one neutral 202 whether the email was new or already
registered (VULN-001); the body never contains `accessToken`/`refreshToken`, so callers
register first and then sign in via `/api/auth/login`.

Email verification (VULN-004): `register-with-company` accounts are created pending
verification (`RequiresEmailVerification`) with a single-use 24 h link token — only its
SHA-256 hash is stored — and a 6-digit OTP (10 min default; only an HMAC-SHA256 digest keyed
with the dedicated `EmailVerification:OtpHashKey` pepper is stored). One welcome email carries
both the code and the link; the raw values exist solely in that email. Until one of them is
redeemed via `POST /api/auth/verify-email` (link) or `POST /api/auth/verify-email/otp`
(`{email, code}`):

- `login` answers the byte-identical 401 `INVALID_CREDENTIALS` body a wrong password gets —
  same PBKDF2 cost, same failure accounting (5th attempt → 423, locked accounts → 423) — so
  the register→login probe cannot tell a new account from an existing one;
- `refresh` refuses with 401 `INVALID_REFRESH_TOKEN` (defense-in-depth; no tokens are ever
  issued before verification).

Verification issues no tokens — sign in afterwards via `/login`. Unknown, expired, consumed,
superseded, attempt-exhausted, unknown-email and already-verified OTP attempts all share one
generic 400 `VERIFICATION_INVALID` body that never echoes the email or code; the OTP `code`
must be exactly 6 ASCII digits (never trimmed or transformed) and is never persisted, logged
or returned. OTP rules: 10-minute lifetime; 5 wrong attempts per issued code (the 5th
invalidates it); 60-second resend cooldown; at most 5 issuances per rolling hour per account
(the OTP sent at registration counts as issuance 1 of the five); at most one active code per
account (a new issuance invalidates the previous one).
`POST /api/auth/resend-verification` answers the same neutral 202 for pending, unknown and
already-verified emails, so account-state, cooldown and hourly-limit decisions are
indistinguishable; the 5/hour/IP framework limit may answer 429 without account information.
Link and OTP coexist: whichever succeeds first invalidates the other channel in the same
transaction (the link row is preserved for audit), so an account can never be activated twice
or end in a contradictory state. Legacy `POST /api/auth/register` is not subject to the
policy (existing behavior preserved). Delivery: SMTP outside Development (startup fails fast
when unconfigured, and when the OTP hash key is missing or shorter than 256 bits); Development
defaults to a git-ignored file drop (`AppData/mail`) and an ephemeral per-process OTP key when
unset. Verification emails are English-only for this MVP — PR2 introduces no localization
framework.

Password recovery (PR3): `forgot-password` performs a normalized Identity email lookup, then
opens one transaction that locks the authoritative `AspNetUsers` row before the account's
token rows. A request inside the 60-second cooldown or at the five-issuance rolling-hour
limit creates no row, invalidates nothing, sends no email and returns the same 202 body as
every other state. An allowed issuance invalidates every previous open token, inserts exactly
one row containing only the lowercase SHA-256 hash of a 32-byte Base64Url token (30-minute
lifetime), commits, and only then queues one email. Unknown accounts never write or send.
The email link places the raw token in the URL fragment, never the query string.
`reset-password` validates the request shape and the configured Identity password policy
(before any token lookup), locks the same user row first, then the presented token row, and
updates the password through Identity (configured password hasher and `SecurityStamp`). It
consumes the presented token, invalidates all other open reset tokens and revokes every
active refresh token in the same commit. Success returns only the generic message above - no
access token, refresh token or session - and every token/account/concurrency failure is the
one generic `RESET_INVALID` body. `RequiresEmailVerification`, `EmailConfirmed`,
`LockoutEnabled`, `LockoutEnd`, `AccessFailedCount`, profile fields, company link and roles
are not changed by reset. `PasswordReset:UrlTemplate` must contain exactly one `{token}`
placeholder in the fragment; non-Development requires an explicitly configured absolute
HTTPS URL and fails startup on a missing, malformed, query-token or unsafe template.
Development may use HTTP only for a loopback host. See `docs/env-vars.md`.

> Residual risk (accepted, access JWTs after password reset): JWTs are stateless and this
> increment does not perform a `SecurityStamp`/token-version lookup. A pre-reset access JWT
> can remain valid until its normal 30-minute expiry even though every refresh token was
> revoked. Changing that requires a future token-version validation design.

> Residual risk (accepted, legacy `POST /api/auth/register` only): register still oracles
> existence via `201`+tokens (new) vs `202` neutral (existing) — full indistinguishability
> is impossible while new accounts immediately receive tokens. Bulk harvesting is blunted
> by the 10/min/IP register limit; targeted single-address checks remain possible by design
> trade-off. `register-with-company` carries no response-level residual, and its duplicate
> path pays a dummy password hash so response timing no longer separates new from existing
> emails in a single probe (residual bias, CPU trade-off and limits: `docs/security-review.md`).
>
> Residual risk (accepted, login only — NOT addressed by VULN-004): login still answers
> faster for unknown emails (no password work, never locks) than for known ones (~PBKDF2
> cost, locks after 5 failures). Tracked as a separate future timing-equalization decision
> (`docs/security-review.md`).

## Projects + Sites

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects` `{name, description?, site?{address, latitude −90..90, longitude −180..180, boundaryGeoJson?, crs?, areaM2>0}}` | 201 + Location | 400, 401 |
| GET | `/api/projects?page=&pageSize=` | 200 PagedResult | 401 |
| GET | `/api/projects/{id}` | 200 ProjectResponse | 401/403/404 |
| PUT | `/api/projects/{id}` `{name, description?, status? Draft\|Active\|Archived, site?, rowVersion!}` | 200 | 400/401/403/404/409 |
| DELETE | `/api/projects/{id}` (explicit child delete order) | 204 | 401/403/404 |

## Engineering Files + Geometry

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects/{id}/files` multipart `file` (≤50 MB) | 201 FileResponse (Valid) | 400 empty, 401/403/404, 409 FILE_DUPLICATE, 413, 415 UNSUPPORTED_FORMAT, 422 INVALID_FILE (stored as Invalid) |
| GET | `/api/projects/{id}/files` | 200 FileResponse[] | 401/403/404 |
| GET | `/api/files/{id}` | 200 FileResponse | 401/403/404 |
| POST | `/api/files/{id}/validate` (re-run) | 200 FileResponse | 401/403/404, 422, 415 |
| POST | `/api/files/{id}/extract-geometry` | 200 GeometryResponse `{crs, areaUnit, totalArea, polygons[{rings, area, bbox}]}` | 401/403/404, 422 (Invalid file or GEOMETRY_EXTRACTION_FAILED) |
| DELETE | `/api/files/{id}` | 204 | 401/403/404 |

Areas are planar CRS units (`deg²` for EPSG:4326) — not m².

## Analysis

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects/{id}/analysis` `{fileId, parameters{vegetationCoverPct 0–100, albedo 0–1, shadingPct 0–100}}` | 201 fresh / 200 replay (same inputs+config) | 400 unknown params, 401/403/404, 422 invalid file/geometry, 500 ANALYSIS_FAILED |
| GET | `/api/analysis/{runId}` | 200 AnalysisRunResponse | 401/403/404, 500 failed run |

`AnalysisRunResponse` carries engine/method/config versions, `inputHash`, per-area
`{polygonIndex, area, value, classification}`, summary counts, `isEstimated: true`.

## Public Analysis Jobs (v1, durable submission)

Asynchronous public analysis endpoints over the persisted job foundation. The run endpoint
performs the complete validation and ownership flow, maps the effective request to the canonical
Python body, and atomically creates or reuses one durable `queued` job. Execution is not
implemented yet: the endpoint never invokes a pipeline, schedules work, writes files, handles
credentials or advances the job beyond `queued`. Status/result are read-only projections. These
routes are separate from the legacy HeatV01 Analysis graph above and share no code path with it.

| Method | Route | Auth | Success | Errors |
|---|---|---|---|---|
| POST | `/api/v1/analysis/run` header `X-Project-Id: <guid>` + closed scientific body (`site_geojson` required; `grid_resolution_m`, `analysis_year`, `analysis_month`, `clip_to_boundary`, `data_confidence_override` optional) | JWT, 10/min per user, body ≤ 4 MiB | 202 Accepted `{job_id, status, status_url, result_url}` + `Location: /api/v1/analysis/status/{job_id}` (`status` is `queued` for a new job or `queued\|running` for an idempotent replay) | 400 `PROJECT_ID_REQUIRED`/`PROJECT_ID_INVALID` or structural request errors (`PIPELINE_REQUEST_JSON_INVALID`/`_ROOT_INVALID`/`_UNKNOWN_FIELD`/`_DUPLICATE_FIELD`/`_FIELD_TYPE_INVALID`), 401, 403 `PROJECT_FORBIDDEN`, 404 `PROJECT_NOT_FOUND`, 413 `PIPELINE_REQUEST_TOO_LARGE`, 422 contract-invalid request (`PIPELINE_REQUEST_TOO_COMPLEX` or any other `PIPELINE_REQUEST_*`), 429 |
| GET | `/api/v1/analysis/status/{job_id}` | JWT | 200 `{job_id, project_id, status, created_at, updated_at, has_result, row_version}` (`status` ∈ `queued\|running\|succeeded\|failed`) | 401, 403 `ANALYSIS_JOB_FORBIDDEN`, 404 `ANALYSIS_JOB_NOT_FOUND`, 500 `INTERNAL_ERROR` (unknown persisted status) |
| GET | `/api/v1/analysis/result/{job_id}` | JWT | 200 fully validated schema 2.0 pipeline response as the response root (no wrapper), `application/json; charset=utf-8` | 401, 403 `ANALYSIS_JOB_FORBIDDEN`, 404 `ANALYSIS_JOB_NOT_FOUND`, 409 `ANALYSIS_NOT_READY` (queued/running) / `ANALYSIS_FAILED` (failed), 500 `ANALYSIS_RESULT_MISSING`/`_INTEGRITY_FAILED`/`_MALFORMED`/`_SCHEMA_UNSUPPORTED`/`_INVALID` |

Every controlled failure in this section is RFC 7807 `application/problem+json` (stable `code`
plus `traceId` extensions; success bodies stay `application/json`). The framework responses are
bodyless and document no ProblemDetails body: the 401 JWT challenge and the 429 rate-limiter
rejection. Not-found details never echo the requested GUID, and a malformed job id fails the
`{job_id:guid}` route constraint with a bodyless framework 404.

The 202 body contains exactly four snake_case fields — `job_id`, `status`, `status_url` and
`result_url` — and never the request JSON, request hash, pipeline mode, credentials, row version,
completion time or result body. `status_url` and `result_url` are the relative paths
`/api/v1/analysis/status/{job_id}` and `/api/v1/analysis/result/{job_id}`; the same status path is
returned in the `Location` header.

Idempotency scope is submitting user + project + request hash. Replaying an identical request
while the job is `queued` or `running` returns that same job (202, same `job_id`, current status).
A `succeeded` or `failed` job is never reused: an identical later request creates a new queued job.
A filtered unique index on the persisted active key enforces one active job per scope in SQL
Server, so concurrent duplicates converge on the database winner rather than creating two active
jobs or returning a collision as 500.

The run gate order is fixed: authentication → `X-Project-Id` header → bounded body read →
single strict parse (one captured UTC instant) → request findings → project existence →
ownership → canonical mapping/hash → atomic create-or-reuse → 202. The project id travels only in
the header (no body or query fallback); a missing header is 400 `PROJECT_ID_REQUIRED`, anything
that is not exactly one non-empty GUID (empty, multiple, non-GUID, all-zero) is 400
`PROJECT_ID_INVALID`. The raw header value is never logged. Every submission — including an
idempotent replay — consumes one rate-limit permit.

The result endpoint verifies the stored payload before serving: 64-hex hash, strict UTF-8
re-encoding, `size_bytes` equality, SHA-256 digest (fixed-time comparison), strict schema 2.0
parse and the full contract validation. Only a fully valid payload is re-serialized through
the strict contract options and served as the root; every failure is a stable
`ANALYSIS_RESULT_*` code (still 500 — stored data the backend cannot serve).

## Scenarios

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects/{id}/scenarios` `{name, baseAnalysisRunId?, parentScenarioId?, parameters?}` (no parent → locked Baseline; parent → Alternative inheriting baseline; parameters validated against the `ScenarioParameters` catalog, max 3) | 201 | 400 incl. UNSUPPORTED_/INVALID_/TOO_MANY_SCENARIO_PARAMETER, 401/403/404 |
| GET | `/api/projects/{id}/scenarios` | 200 ScenarioResponse[] | 401/403/404 |
| GET | `/api/scenarios/{id}` | 200 | 401/403/404 |
| PUT | `/api/scenarios/{id}` `{name?, parameters?, rowVersion!}` (alternatives only; Version++; catalog-validated) | 200 | 400 incl. parameter codes, 401/403/404, 409 SCENARIO_LOCKED / stale |
| POST | `/api/scenarios/{id}/analyze` `{fileId?}` (baseline-run file default) | 201 fresh / 200 replay | 401/403/404, 422 no-source/geometry |

## Comparison

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/projects/{id}/comparison?baselineId=&alternativeId=` | 200 ComparisonResponse `{whatChanged, environmental{areas, means, transitions}, cost{status|totals}, feasibility, tradeoffs}` | 400 missing query/unanalyzed/kind-mismatch/geometry-mismatch, 401/403/404 |

Cost dimension fills from scenario-linked Calculated estimates, else Unavailable.

Feasibility dimension stays Unavailable (`No feasibility data linked to these scenarios yet`):
no comparison-feasibility methodology exists, and calculated scenario costs alone
do not create a feasibility verdict.

## Recommendations

| Method | Route | Success | Errors |
|---|---|---|---|
| GET | `/api/projects/{id}/recommendations?runId=` (default: newest current, succeeded, supported, result-bearing run; an explicit `runId` must be equally eligible) | 200 RecommendationResponse[] `{problem, cause, intervention, expectedImpact, ruleCode, evidenceSource, evidenceLevel, feasibility, confidence: null, scientificReferences[], cost: {Calculated when linked | Unavailable} truthful summary}` | 400 no analysis, 401/403/404, 422 NO_EVIDENCE (rule unknown/inactive; nothing stored) |

Evidence is Calculated (problem) / Estimated (preventive) — never Validated.

Feasibility is a heuristic recommendation-level string (High/Medium/Low bands on
intervention magnitude under the current vegetation rule), not a validated
engineering verdict: not technical feasibility, affordability, or constructability.
It is persisted at generation and is independent of any later linked CostEstimate
status; `confidence` remains null and `EvidenceLevel` does not validate it.

## Cost Estimates

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects/{id}/cost-estimates` `{quantity?≥0 (nullable), unit, unitPrice?\|itemCode?, currency?=USD, recommendationId?, scenarioId?}` (quantity omitted + rec + m² → derived from polygon area as `DerivedFromGeometry`, else 400) | 201 (Calculated or Unavailable; response includes `quantitySource`) | 400 neither price nor code / bad links / quantity missing, 401/403/404 |
| GET | `/api/projects/{id}/cost-estimates` | 200 list | 401/403/404 |
| GET | `/api/cost-estimates/{id}` | 200 | 401/403/404 |

## Reports

| Method | Route | Success | Errors |
|---|---|---|---|
| POST | `/api/projects/{id}/reports` `{format?=Json\|Html, baselineScenarioId?, alternativeScenarioId?}` | 201 ReportResponse `{format, version, payloadHash, hasFile, content}` | 400 bad format, 401/403/404 |
| GET | `/api/reports/{id}` | 200 ReportResponse | 401/403/404 |
| GET | `/api/reports/{id}/file` | 200 text/html download (HTML reports; JSON → 404) | 401/403/404 |

Report `costs` is a project-wide aggregate over Calculated estimates:
`{calculatedCount, unavailableCount, status, reason, calculatedTotal?, currency?}`.
`status` is `Calculated` only when every Calculated estimate shares one currency
(total + currency reported); mixed currencies or no Calculated estimates yield
`Unavailable` with `reason` and null total/currency — never a cross-currency sum,
never `0 USD`. No currency conversion exists in the MVP.

Report `spatialReferences` is reference-only spatial identity (no coordinates,
rings, GeoJSON, images, or maps): `{polygonIndexBase, displayedAnalysis,
recommendationContext, comparisonBaseline?, comparisonAlternative?}`. Each run
reference carries `{scenarioId?, analysisRunId, sourceEngineeringFileId?,
liveEngineeringFileId?, inputHash, geometryHash?, fileHash?, geometryCrs?,
polygonCount, retrieval {method, relativePath, requiresSourceFile}}`;
`recommendationContext` records `{recommendationAnalysisRunId,
sameAsDisplayedAnalysis, recommendationCount}` instead of duplicating the block
and exists with count 0 when evaluation produced no rows.
`sourceEngineeringFileId` is the historical snapshot identity (survives source
deletion); `liveEngineeringFileId` is the current FK (null after deletion).
`polygonIndexBase` is 0 (positional over the extraction polygon array).
Resolution chain: report `analysisRunId` → `GET /api/analysis/{runId}` (yields
`fileId`) → `POST /api/files/{fileId}/extract-geometry` (yields CRS, rings, and
polygons in index order; owner-scoped; requires the source file). Baseline and
alternative have separate references (comparison checks polygon counts, not
identical hashes). `geometryCrs` is null when not persisted — `Site.Crs` is never
substituted. `GeometryResponse` exposes no hash, so endpoint hash comparison
requires a future additive change. Numeric report content stays readable and
immutable after source-file deletion; live geometry retrieval may then 404.

## System

| Method | Route | Auth | Notes |
|---|---|---|---|
| GET | `/health/live`, `/health/ready` (incl. `urbanova-db` probe when configured) | anon | 200 |
| GET | `/api/system/info` | anon | build/env metadata |
| GET | `/`, `/swagger`, `/swagger/v1/swagger.json` | anon (Development docs) | — |
| POST | `/api/companies` `{name, description?, companyType?, companySize?, industry?, country?, city?, address?, website?}` | JWT | 201 CompanyResponse | 400 |
| GET | `/api/companies` | JWT | 200 CompanyResponse[] (with member counts) | 401 |
| GET | `/api/companies/{id}` | JWT | 200 CompanyResponse | 401/404 |
| PUT | `/api/companies/{id}` `{name, description?, companyType?, companySize?, industry?, country?, city?, address?, website?}` | JWT | 200 CompanyResponse | 400/401/404 |
| DELETE | `/api/companies/{id}` | JWT | 204 (members unlinked, never deleted) | 401/404 |
| GET | `/api/users` | JWT | 200 DirectoryUserResponse[] (user + company) | 401 |
| GET | `/api/users/{id}` | JWT | 200 DirectoryUserResponse | 401/404 |

Company profile fields are optional on the CRUD routes — they are required only in
multi-step registration (`POST /api/auth/register-with-company`) — but when provided they
are validated against the same allowed values (`null` clears a field on PUT).

## Error codes

`EMAIL_TAKEN (internal only — both register endpoints return a neutral 202 for duplicates), INVALID_CREDENTIALS, INVALID_REFRESH_TOKEN,
ACCOUNT_LOCKED, REGISTRATION_INVALID, VERIFICATION_INVALID,
NOT_FOUND, FORBIDDEN, CONCURRENCY_CONFLICT, SCENARIO_LOCKED, EMPTY_FILE,
FILE_DUPLICATE, FILE_TOO_LARGE, UNSUPPORTED_FORMAT, INVALID_FILE,
GEOMETRY_EXTRACTION_FAILED, NO_ANALYSIS, NO_EVIDENCE, INVALID_COMPARISON, INVALID_COST,
INVALID_REPORT, INVALID_SCENARIO, UNSUPPORTED_SCENARIO_PARAMETER,
INVALID_SCENARIO_PARAMETER, TOO_MANY_SCENARIO_PARAMETERS,
ANALYSIS_FAILED, FILE_STORAGE_ERROR, INTERNAL_ERROR`

Public analysis jobs: `PROJECT_ID_REQUIRED, PROJECT_ID_INVALID, PROJECT_NOT_FOUND,
PROJECT_FORBIDDEN, ANALYSIS_JOB_NOT_FOUND, ANALYSIS_JOB_FORBIDDEN,
ANALYSIS_NOT_READY, ANALYSIS_FAILED, ANALYSIS_RESULT_MISSING, ANALYSIS_RESULT_INTEGRITY_FAILED,
ANALYSIS_RESULT_MALFORMED, ANALYSIS_RESULT_SCHEMA_UNSUPPORTED, ANALYSIS_RESULT_INVALID`
(`PIPELINE_REQUEST_*` codes are listed in `docs/pipeline-integration-status.md`).
