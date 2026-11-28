# Security Review — register-with-company (VULN-001…VULN-004, VERIFY-001)

Review basis: the uncommitted registration-hardening changes for `POST /api/auth/register-with-company`
(feature commit `78a354a`; fixes and mitigations live in the working tree until committed).
Evidence: unit + integration suites, live probes against the Development server on
`localhost:5202`, and server logs. Findings keep the numbering delivered across the two
security-review passes.

## Findings and status

| ID | Finding | Severity | Status |
|---|---|---|---|
| VULN-001 | register-with-company response oracle (`201`+tokens vs `202` neutral) | Medium | **Fixed** — one byte-identical 202 for new/existing emails; no tokens or session; weak-password `400` is identical for both because the policy check runs before the email lookup. |
| VULN-002 | legacy `POST /api/auth/register` oracle (`201`+tokens vs `202` neutral) | Medium | **Accepted (documented)** — legacy-only; see the residual note in `docs/api.md`. |
| VULN-003 | register-with-company timing oracle (duplicate ≈3 ms vs fresh ≈60 ms) | Medium | **Mitigated (this change)** — see below. A residual ≈15 ms bias remains and is measurable by sampling; not claimed eliminated. |
| VULN-004 | register→login two-step enumeration (login `200` vs `401` after a neutral registration) | Medium | **Fixed (this change)** — wizard accounts require email verification before first sign-in; unverified sign-in is indistinguishable from invalid credentials (section below). A login-only timing/lockout residual remains accepted and documented — not claimed fixed. |
| VERIFY-001 | company authorization model (any authenticated user can manage companies) | — | **Open** — awaiting the intended ownership/access decision; unchanged. |

## VULN-003 mitigation: dummy password hash on the duplicate path

**Change.** When `RegisterWithCompanyAsync` finds the email already registered, it now
performs a throwaway `users.PasswordHasher.HashPassword(existing, request.Password)` call
before answering the neutral 202 (`src/Urbanova.Infrastructure/Auth/AuthService.cs`). The
hasher is the configured instance `CreateAsync` itself uses, and the user context is the
existing account returned by the lookup. The computed hash is discarded — never persisted,
never logged. Fresh registrations are unchanged (they already hash for real); the extra
work is paid only by duplicate requests.

**What it reduces.** Measured on the Development server (same machine, warm process,
same payload resent 3× per branch; server-side action times):

| | fresh | duplicate | gap |
|---|---|---|---|
| before | 56–63 ms (avg ≈ 59) | 2.4–3.2 ms (avg ≈ 2.6) | ≈ 56 ms (≈ 20×) |
| after | 57–73 ms (avg ≈ 64) | 49–50 ms (avg ≈ 49) | ≈ 15 ms (≈ 1.3×) |

Client-observed latency mirrors this (after, warm: fresh 59–76 ms, duplicate 50–52 ms;
the first request after process start is JIT-cold ≈ 1.4 s and was excluded). The old
signal — a duplicate answering ≈20× faster, separable from a single probe — is gone;
the response body stays byte-identical.

**What remains.** A residual ≈15 ms systematic difference survives: the fresh path still
performs work the duplicate path deliberately does not (Identity's uniqueness queries,
three row inserts, transaction commit — ≈6–10 ms of DbCommands plus CPU). A single
request can no longer classify an email; with repeated sampling on a low-jitter link the
residual may still be statistically recoverable (the shared `auth-register` limit of
10/min/IP slows that). Flattening it fully would need dummy writes/commit on the
duplicate path — rejected as disproportionate — or asynchronous registration (a product
change). Timing enumeration is therefore **reduced, not eliminated**.

**CPU trade-off.** Duplicate probes now cost one PBKDF2 hash each (≈50 ms on this
machine) — exactly what every fresh registration already paid. Worst case per IP stays
bounded by the `auth-register` limit: ~0.5 s CPU/min/IP, the same ceiling as legitimate
registrations, and probing is no longer cheaper than registering. The hash runs on the
request thread, matching `CreateAsync`'s existing behavior.

**Verification.**
- Integration regression test with no wall-clock assertions: a `CountingPasswordHasher`
  test decorator replaces the configured hasher and proves exactly one PBKDF2 call on
  both branches, and that the duplicate-path hash runs against the existing account's id
  (`RegisterWithCompany_DuplicateEmail_PaysTheSamePasswordHashWorkAsFresh`). Verified to
  fail against the pre-mitigation code.
- Existing response-parity, token-free, and atomicity tests still pass; live probes on
  the same payload: byte-identical 202s, duplicates persist nothing (server log shows a
  single `SELECT` per duplicate; the 6 fresh registrations in two probe batches produced
  exactly 6 `AspNetUsers` inserts).
- Full suites: build 0 errors; unit 192/192; integration 142/142 at this review's
  verification run (149/149 in the committed change-set, which adds seven
  test-database-isolation regressions).

## VULN-004 mitigation: email verification before first sign-in

**Change.** `register-with-company` now creates the account in a pending-verification state
(`AspNetUsers.RequiresEmailVerification = true`) together with a single-use verification
token in the SAME transaction (`EmailVerificationTokens`: 32 CSPRNG bytes, Base64Url raw
value delivered only by email, SHA-256 hex stored, 24 h default lifetime). Redemption is
`POST /api/auth/verify-email`: hash lookup → atomic conditional consume
(`ConsumedAt == null AND ExpiresAt > now` in one `UPDATE`) → clears the flag and sets
`EmailConfirmed` in the same transaction. No tokens are issued by verification — the caller
signs in afterwards via `/login`. PR2 adds the companion OTP route and resend flow; see the
PR2 section below.

**Why the login gate cannot be probed.** An unverified sign-in takes the same path shape
as a wrong password: 401 with the byte-identical `INVALID_CREDENTIALS` body; a locked
account answers 423 before any password work; otherwise the submitted password is verified
against the stored hash (`CheckPasswordAsync` — same PBKDF2 cost, result discarded) and the
attempt is counted as a failure (`AccessFailedAsync`), reproducing the exact 401 → … → 423
progression — a correct password on an unverified account does NOT reset the counter,
exactly like a wrong password anywhere else. Distinguishable alternatives (403
`EMAIL_NOT_VERIFIED`, `SignIn.RequireConfirmedEmail = true`) were rejected because either
re-opens the register→login oracle. `refresh` additionally refuses accounts pending
verification (401 `INVALID_REFRESH_TOKEN`, no rotation) as defense-in-depth.

**Token discipline.** Unknown, expired and already-consumed tokens produce ONE generic 400
`VERIFICATION_INVALID` body; the raw token is never persisted, never logged (dispatch
failures log subject + masked recipient only) and never appears in any API response or
OpenAPI example. Delivery is queued in-process and sent by a background service AFTER
commit, so SMTP/file-drop latency never reaches the neutral 202 (preserves the VULN-003
timing posture). Non-Development fails fast at startup when no provider is configured
(a wizard account without a delivered email can never sign in — silence would strand it).

**Migration.** `20261017040223_EmailVerification` adds the `bit NOT NULL DEFAULT 0` column
(existing users keep `false` → policy not applied, behavior preserved) and the token table
(unique index on `TokenHash`). Applied to `Urbanova_Dev` for manual testing: existing user
row unchanged (same id/email, flag `0`), database not recreated (`create_date` unchanged).

**Verification.**
- Integration: `EmailVerificationTests` (9 tests) — hashed single-use token + email
  delivery; duplicate registration sends no second email/token; unverified login parity
  (cross-account body comparison vs a wrong password, mixed correct/wrong 401→423 lockout
  progression, 423 while locked); verification activates the account, issues no tokens and
  login/refresh/`/me` work afterwards; reuse/unknown/expired share one identical 400;
  refresh refusal without rotation; legacy register exempt; empty-token 400.
- Unit: verification-token format/hash determinism/uniqueness; validator bounds; email DI
  fail-fast policy (None/FileDrop/Smtp-host missing outside Development; FileDrop
  Development-only).
- Full suites: build 0 errors; unit 205/205; integration 158/158.

**Residuals (accepted, documented — not claimed fixed).**
- Login-only timing/lockout oracle: unknown emails answer fast (no password work, never
  lock); known emails pay ~PBKDF2 and lock after 5 failures. VULN-004 does not address
  this; it is a separate future timing-equalization decision.
- Resend now exists (PR2): a pending account can request a fresh OTP after the 60-second
  cooldown and within the 5-per-rolling-hour account budget; resend is neutral for unknown,
  already-verified, cooling-down and limit-reached accounts. Delivery remains in-process and
  best-effort (no outbox/retry) — a lost message can be re-requested, but a transport failure
  is not surfaced to the caller.
- `EmailConfirmed` is set on verification only; it is not used as the gate (the dedicated
  `RequiresEmailVerification` flag is), so legacy accounts and existing users are
  unaffected.

## Notes

- The `auth-register` rate limit (10/min/IP, shared by both register endpoints) bounds
  all of the above; per-account lockout (5 failures → 15 min) covers login.
- The dummy hash output is never compared, persisted, or logged; no password material is
  recorded anywhere on the duplicate path.

## PR #1 — registration profile alignment (additive review notes)

Scope: `POST /api/auth/register-with-company` gains `confirmPassword` + optional `linkedIn`;
`GET /api/auth/me` additively returns `linkedIn?`; offered Role/CompanyType/Industry values
are aligned (legacy values remain accepted). No route, token, session, lockout or rate-limit
changes were made. Legacy `/register` successful registration and duplicate-email behavior
remain unchanged; its validation failures now use the same aligned ProblemDetails envelope
as the other Auth routes.

- **Validation envelope.** Auth validation failures now answer `application/problem+json`
  (RFC 7807) with `status 400`, `title`/`detail`, `instance = request path`, per-field
  `errors`, plus the `code = VALIDATION_FAILED` and `traceId` extensions. This applies to
  both FluentValidation failures and automatic missing-required-field/model-binding failures
  on `/register`, `/register-with-company`, `/login`, `/verify-email` and `/refresh`;
  previously `ValidationProblem` was serialized as `application/json` because the
  controller-level `[Produces("application/json")]` rewrites content types on
  `ObjectResult`. The shared Auth factory now emits an explicit `JsonResult` with the
  problem+json media type for both paths. Error messages never echo rejected values
  (passwords and raw input stay out of the body); no exception or stack-trace detail is
  exposed.
- **`confirmPassword` (write-only).** Required, max 100, compared exactly with `password`
  (no trimming — whitespace is part of the password). The comparison runs in the API
  validator before any email lookup, password hashing or transaction, so a mismatch
  returns `400 VALIDATION_FAILED` with a `ConfirmPassword` field error and creates no
  account, company, token or email. The value is never persisted, returned, logged or
  included in the ProblemDetails payload. The generated OpenAPI marks the property as
  required, non-nullable and `writeOnly: true`; it is absent from response schemas.
- **`linkedIn` (optional).** Blank/whitespace → stored `NULL`. Present values must be
  HTTPS LinkedIn personal profile URLs (`linkedin.com` or an exact `.linkedin.com`
  subdomain suffix, path `/in/<profile>`, no query, fragment, user info or non-default
  port, ≤500 chars after trim); company URLs, lookalike hosts, plain usernames and `http`
  are rejected with `400 VALIDATION_FAILED` and a `LinkedIn` field error before any DB
  work. The accepted value is canonicalized (trim, lowercase scheme/host, trailing slash
  removed, slug casing preserved) and stored only on the Domain `Users.LinkedInUrl` column
  (`nvarchar(500) NULL`, no index/uniqueness/backfill). No external request is made and
  profile ownership is never verified — the value is a display link, never a claim.
- **Identity boundary.** No LinkedIn or confirmation data is added to
  `AspNetUsers`/`UrbanovaIdentityUser`; `/me` serializes the public field as `linkedIn`
  but never the internal `LinkedInUrl` name.
- **Value catalogs.** Offered lists are exposed in OpenAPI as enums and examples (legacy
  `Engineer` and `Architecture & Engineering` are deliberately absent from the document);
  the API continues to accept legacy values case-insensitively and stores them unchanged —
  no data rewrite, no remap, no deprecation. Unknown values answer one generic, safe
  message per field.
- **Out of scope for PR1 (guarded by tests at that time):** forgot/reset password, logout,
  refresh-concurrency hardening, Google/LinkedIn SSO, external identities,
  plans/subscriptions/billing/entitlements, removal or redirection of legacy routes. (PR2
  added email OTP + resend; PR3 adds the scoped forgot/reset-password flow. No SMS OTP,
  device binding or IP persistence is introduced.)
- **Validation (this PR).** Targeted focused suites green (unit 167/167, integration
  55/55); full suite 1047/1047 passed (unit 797/797, integration 250/250; 0 failed,
  0 skipped); build 0 warnings/0 errors; `dotnet list package --vulnerable
  --include-transitive` reports no vulnerable packages; migration reviewed (adds only
  `Users.LinkedInUrl nvarchar(500) NULL`); nothing staged, committed or pushed.

## PR2 — email OTP + verification resend (additive)

**Scope.** Adds `POST /api/auth/verify-email/otp` and `POST /api/auth/resend-verification`
plus the additive `EmailOtpChallenges` table; the link flow, legacy register, login and
refresh behavior are unchanged. No SMS, device, IP or email persistence.

**Secrets at rest.** The 6-digit code is generated from `RandomNumberGenerator` and stored
only as HMAC-SHA256 (key: `EmailVerification:OtpHashKey`, at least 32 UTF-8 bytes) — never
plaintext, and never as a bare SHA-256 of the code. Non-Development startup fails fast when
the key is missing or weak; Development alone falls back to an ephemeral per-process key
(warning at startup). Hash comparison is fixed-time; the raw code is never returned, logged
or placed in an exception. Registration sends one email carrying both the OTP and the link;
resend sends the OTP only (an earlier link, if still valid, remains usable until its own
expiry). Email bodies are never logged; a delivery-failure log carries only the constant
subject and a masked recipient.

**Enumeration and limits.** OTP verification returns one generic 400 body for wrong, expired,
consumed, superseded, attempt-exhausted, unknown-email and already-verified cases, never
echoing the email or code. Resend always answers the same neutral 202 for pending, unknown
and already-verified emails; cooldown and hourly suppression are invisible in the response.
Account budgets (60 s cooldown, 5 issuances per rolling hour — the OTP sent at registration is
issuance 1 of the five, 5 wrong attempts) are enforced transactionally; the per-IP framework
limits (10/min OTP, 5/hour resend, `QueueLimit = 0`) may answer 429 without account detail. Residual: resend's unknown/verified fast path performs
less work than the pending transaction, so timing is not equalized (status/body parity is
exact), and delivery remains best-effort (no outbox or retry).

**Concurrency and coexistence.** The resend transaction first re-reads the Identity row under
`UPDLOCK, HOLDLOCK` — the same first lock both verification paths take — so a verification that
commits after the pre-transaction lookup suppresses the issuance (no challenge, no invalidation,
no email, same neutral 202). It then reads the account's challenge rows under `UPDLOCK, HOLDLOCK`,
making the cooldown/limit check, invalidation and insertion one critical section; the filtered
unique index on open `UserId` rows is the final backstop (the loser stays neutral). Both
verification paths first gate on the Identity user row
(`RequiresEmailVerification && !EmailConfirmed`), then consume their own artifact and
invalidate the other channel in one transaction — link success invalidates the active OTP;
OTP success consumes outstanding link rows while preserving them for audit. Exactly one
concurrent success can flip the account.

**Validation.** Build 0 warnings/0 errors; unit 826/826; integration 280/280 (1106/1106 total,
0 skipped); `dotnet list package --vulnerable --include-transitive` reports no vulnerable
packages; the migration adds only `EmailOtpChallenges` and its two indexes with a valid Down;
OpenAPI exposes both routes with the approved statuses/media types and fake examples; nothing
staged, committed or pushed. `README.md` still describes the pre-PR2 "no resend" behavior —
left unchanged deliberately and reported as a deferred docs update.

## PR3 - forgot/reset password (additive)

**Scope.** Adds `POST /api/auth/forgot-password`, `POST /api/auth/reset-password` and the
dedicated `PasswordResetTokens` table. No frontend, OTP/SMS, email-verification, logout,
JWT-version/SecurityStamp lookup, refresh-concurrency, SSO, MFA, billing, account-deletion or
legacy-retirement change is included.

**Secrets at rest and link construction.** A reset token is 32 bytes from
`RandomNumberGenerator`, Base64Url-encoded (43 characters). Only its lowercase SHA-256 hex is
stored (`nchar(64)`, unique); the plaintext exists only in the delivered email. Lifetime is the
configured 30 minutes. The configured link template must contain exactly one `{token}` in the
URL fragment; the token is never placed in the query string. Non-Development startup fails fast
on a missing/malformed/query-token/credential-bearing template or anything other than an
explicit absolute HTTPS URL. Development permits HTTP only for a loopback host. The committed
default is therefore Development-only and is not a production URL.

**Forgot-password parity.** A normalized Identity lookup is followed by one transaction that
locks the authoritative `AspNetUsers` row first (`UPDLOCK, HOLDLOCK`) and then the account's
token rows (parameterized SQL). Unknown, pending-verification, verified, locked, deleted,
cooling-down and hourly-limit-reached accounts all receive the byte-identical 202 body.
Suppressed requests create no row, invalidate nothing and send no email. An allowed issuance
invalidates every previous open token, inserts exactly one hash-only row and commits before
queuing exactly one email. The account budget is a 60-second cooldown and 5 issuances in the
rolling previous hour; the framework separately permits 5/hour/IP. The filtered unique index on
open `UserId` rows is the final backstop, so parallel first requests and existing-token races
produce at most one open token and one allowed email; losers stay neutral.

**Reset validation and atomicity.** Request shape is checked by FluentValidation; the configured
Identity password validators then run before any token lookup. A policy failure returns the same
`VALIDATION_FAILED` `application/problem+json` envelope for known and unknown tokens, and no
token is consumed. A valid token path locks the same user row first, then the presented token
row, checks `ConsumedAt`/`InvalidatedAt`/`ExpiresAt`, and updates the password through Identity
`RemovePasswordAsync` + `AddPasswordAsync` - the configured password hasher and a rotated
`SecurityStamp`. In the same commit it conditionally consumes exactly that token, invalidates
every other open reset token and revokes every active refresh token for that user. Success
returns only the generic message and issues no access token, refresh token or session.

Unknown, expired, consumed, invalidated, superseded, deleted-account and losing-concurrency
tokens share one `400 application/json` `RESET_INVALID` ProblemDetails body (title/code/detail,
instance, non-empty `traceId`). Parallel resets therefore yield exactly one success and generic
losses, never partial revocation or contradictory state. `RequiresEmailVerification`,
`EmailConfirmed`, `LockoutEnabled`, `LockoutEnd`, `AccessFailedCount`, role membership, company
link and domain profile are preserved; a pending account still cannot sign in and a locked
account remains locked after a successful reset.

**Logging.** `ForgotPasswordRequest` and `ResetPasswordRequest` redact the email, token and both
password fields in `ToString` while keeping positional-record JSON/model binding/equality. Real
host tests capture every log level (including MVC Trace), structured values and exception text,
and prove the submitted email, reset token and both passwords never appear; the failed-delivery
branch logs only a masked recipient and the constant subject, never the email body. Request
passwords are never persisted in plaintext, returned, logged or echoed in validation errors.

**Residuals (accepted, documented).** Access JWTs are not version-checked and may remain valid
until their current 30-minute expiry after a reset; only refresh tokens are fully revoked.
Email dispatch remains in-process, best-effort and at-most-once (no outbox/retry) and is
queued only after commit. The per-IP limits are in-memory and depend on `RemoteIpAddress`; no
forwarded-header trust or distributed limiter is present. There is no reset-token cleanup job,
password history/reuse prevention, MFA step-up or account-deletion cascade. Suppressed/unknown
forgot requests do less database work than an allowed issuance, so status/body parity is exact
but timing is not equalized.

**Validation.** Focused unit and integration suites cover the migration (fresh/upgrade/Down and
shape), DTO equality/secrecy, validators, token format/hash, neutral issuance, cooldown,
rolling-hour cap, invalidation, parallel issuance, reset success, replay/all failure artifacts,
policy-before-lookup, pending/locked/profile preservation, concurrent resets, reset-vs-forgot,
deleted accounts, 429 limits, OpenAPI and real Trace-level log secrecy. Full mandatory validation
results are recorded in the delivery report. `README.md` still lists stale pre-PR2/pre-PR3 Auth
routes and is deliberately unchanged in this PR; it is reported as a deferred docs update.
