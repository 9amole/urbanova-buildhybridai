# Urbanova — Sign in with Google (secure integration)

Scope: `POST /api/auth/google` + `GoogleSignInButton` / `googleIdentity.js`. This is a **.NET-only**
feature; the React frontend sends the Google ID token **only** to the .NET backend; nothing calls
Python; **no** `/api/v1/auth/google` alias exists. There is **no Google client secret** anywhere.

## What was ported (and what was not)

Controlled manual port from two allowed historical commits, adapted to current main:

- `fcfba46` — `feat(auth): add Sign in with Google ID token exchange and UI`
- `1e9bc84` — `feat(auth): polish Sign in with Google UI, edge-case hardening, and tests`

**Not** imported: `bbfb304`, `8571fb4`, `b001d50`, `bac1e833`, `826c260`, `02f50e7`, `346f2c4`,
`2f6d0e3`, `8533442`, `79498d6`, or any other historical dev commit; no cherry-pick; no merge of
`origin/dev`; no wholesale file replacement; nothing outside the Google feature scope. No historical
change-password/reset-password implementations are imported; **current `AccountController` and
`AuthService` password-reset/session behavior remains authoritative**. The unsafe historical
auto-linking of pending/unverified accounts is **corrected** (see Account linking).

## Configuration

Dedicated section (`backend/src/Urbanova.Api/appsettings.json`, overridable via user-secrets /
environment `GoogleAuth__*` / `appsettings.Local.json`; **no real client ID or secret committed**):

```jsonc
"GoogleAuth": {
  "ClientIds": [],                                  // empty = SAFE-DISABLED
  "JwksUri": "https://www.googleapis.com/oauth2/v3/certs",
  "MaxTokenAgeMinutes": 60
}
```

- **`ClientIds`** — allowed Google OAuth 2.0 Web Client IDs (audience). Empty/whitespace ⇒ feature
  off; every Google login returns **503 `GOOGLE_AUTH_NOT_CONFIGURED`**. These are public
  identifiers, not secrets. Provide via `GoogleAuth__ClientIds__0=…`.
- **No Google client secret exists.** Google Identity Services ID tokens are verified asymmetrically
  against Google's public JWKS. **No fallback** to `Jwt:Key`, `AiEngine:BridgeKey`, or
  `AiEngineService:ServiceKey` (Jwt key isolation, AiEngine `BridgeKey`, AiEngineService `ServiceKey`
  remain separate). No `Jwt:Key` reuse. Configuration errors never expose secrets or tokens.
- **`JwksUri`** — Google JWKS endpoint. **Must be an absolute HTTPS URI.** **Production
  (non-Development, non-Testing) must use the official Google JWKS host `https://www.googleapis.com/oauth2/v3/certs`**
  unless an **explicit evidence-backed test override** is used; any non-official host is **test-only**.
  Invalid configuration **fails closed** (app startup rejects; verifier returns 503 / `GOOGLE_TOKEN_INVALID`).
- **`MaxTokenAgeMinutes`** — **evidence-backed safe value: `60`.** Google issues ID tokens with a
  **one-hour (3600 s)** lifetime; per Google verification guidance acceptance is capped at that
  lifetime, so `60` minutes + a separate bounded **2-minute clock skew** rejects anything older
  regardless of `exp`. Must be positive. (Choosing `< 60` tightens replay further.)
- **Clock skew: maximum 2 minutes** (`GoogleAuthOptions.MaxClockSkewMinutes`).

### Frontend

`VITE_GOOGLE_CLIENT_ID=` (`frontend/.env.example`; public client ID; **no secret**). **Empty ⇒ the
button hides safely.** The **backend `GoogleAuth:ClientIds` must include the same ID**; the backend
remains authoritative. No production mock behavior. No historical change-password API is added.

## Backend contract

`POST /api/auth/google` — `[AllowAnonymous]`, `[EnableRateLimiting("auth-login")]` (same per-IP
auth-login rate limit), `[TypeFilter(AuthValidationEnvelopeFilter)]`. Body: **`GoogleLoginRequest`**
with **only `idToken`** (bounded 8192, compact-JWS shape; raw token never echoed). No
tenant/organization/role/CompanyId/PlatformAdmin field exists or is read. No `/api/v1/auth/google`.

Stable responses: **200** `AuthResponse` · **400** validation · **401** `GOOGLE_TOKEN_INVALID` /
`GOOGLE_EMAIL_UNVERIFIED` · **403** `GOOGLE_ACCOUNT_MISMATCH` / `ACCOUNT_UNAVAILABLE` /
`GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY` · **423** `ACCOUNT_LOCKED` · **503**
`GOOGLE_AUTH_NOT_CONFIGURED`. No raw Google token in any response. `GoogleLoginRequest.ToString()`
redacts `idToken`.

**Error mapping (F-08).** Stable responses additionally include **500 `GOOGLE_LOGIN_FAILED`**.
Authentication failures are NOT converted to 500; internal failures are NOT 401. No internal exception
detail is exposed (fixed safe message; no Identity `IdentityResult` description surfaced; no token/JWKS
content; no raw claims). Selected mapping:

- invalid Google credential `GOOGLE_TOKEN_INVALID` -> **401** (incl. bad signature/issuer/audience/
  exp/nbf/iat, unusable JWKS, redirect, size-cap; sanitized); `GOOGLE_EMAIL_UNVERIFIED` -> **401**.
- request-shape validation -> **400** `VALIDATION_FAILED`.
- `GOOGLE_ACCOUNT_MISMATCH` -> **403**; `ACCOUNT_UNAVAILABLE` -> **403**;
  `GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY` -> **403**.
- `ACCOUNT_LOCKED` -> **423**.
- not configured / invalid JWKS configuration / no client IDs -> **503 `GOOGLE_AUTH_NOT_CONFIGURED`**.
- **genuine internal / invariant / persistence / account-activation failure** -> **500
  `GOOGLE_LOGIN_FAILED`**: Identity `UpdateAsync`/`RemovePasswordAsync`/`AddLoginAsync` failure,
  `DbUpdateException`, account could not be created/activated, concurrent conflict not safely
  resolved, non-`AuthException` from verification. `GOOGLE_LOGIN_FAILED` is stable **500**, never
  **401**. F-03 concurrency either resolves safely to the same account/session or surfaces
  `GOOGLE_LOGIN_FAILED` (500) with the database left consistent. Every source of `GOOGLE_LOGIN_FAILED`
  is reviewed; no source maps an internal failure to a credential error.

Added contracts: `GoogleLoginRequest`, `GoogleVerifiedIdentity`, `GoogleLoginRequestValidator`,
`IGoogleTokenVerifier`, `IAuthService.GoogleLoginAsync`.

## Google token verification (`GoogleIdTokenVerifier`)

- **RS256 only** (`ValidAlgorithms=[RsaSha256]`, `RequireSignedTokens`, explicit header re-check;
  rejects HS256 algorithm-confusion, `none`, etc.). Asymmetric signature validation.
- **Google JWKS** (`GoogleAuth:JwksUri`, `IHttpClientFactory("GoogleJwks")`, 10 s timeout).
- **Issuer:** `https://accounts.google.com` **or** `accounts.google.com`.
- **Audience** against configured `ClientIds`.
- **`exp` required + validated**; **`nbf` validated when present**; **bounded 2-minute clock skew**.
- **`iat` required + numeric (JSON number, integer seconds) + validated**; **reject `iat` unreasonably
  in the future** (> `now + 2 min`); **explicit maximum token age** `MaxTokenAgeMinutes` (+2 min skew).
  (Microsoft.IdentityModel does not validate `iat`; this verifier adds strict checks on the verified
  payload.)
- **`email_verified` must be `true`** (JSON `true`, or `"true"`); `false`/missing → **401
  `GOOGLE_EMAIL_UNVERIFIED`**.
- **`sub` required + bounded** (≤256); **`email` required + bounded** (≤256). Email matching uses
  normalized (Identity `NormalizedEmail`) lookup; **`sub` is authoritative after linking**.
- **Only four claims cross the boundary** (`Subject`, `Email`, `EmailVerified`, `FullName`). No
  `hd`, role, tenant, `CompanyId`, `PlatformAdmin`, nonce, or any other claim is read or trusted.
- **No raw token in exceptions, logs, audit, or results.** **No third-party exception content** that
  could echo token material. **No JWKS content logged.** Logging emits only a fixed reason +
  exception **type name**. JWKS errors sanitized → `GOOGLE_TOKEN_INVALID`.
- **JWKS cache + controlled refresh:** bounded cache (1 h), single-flight (`SemaphoreSlim`),
  **atomic cooldown-throttled (60 s) single forced refresh** on unknown key / bad signature, re-check
  cached keys; empty/invalid JWKS rejected; **JWKS response hard byte cap (1 MiB)**; official-host
  validation.
  - **F-04 atomic cooldown:** the forced-refresh cooldown check/set is atomic
    (`Interlocked.CompareExchange` on an Unix-ms timestamp, additionally serialized inside the
    existing refresh semaphore); concurrent invalid-signature callers share one cooldown state;
    **at most one forced JWKS refresh starts per window**; no unbounded retry; **no global lock
    around normal cached-key validation**; key rotation still succeeds.
  - **F-05 bounded streaming:** `HttpCompletionOption.ResponseHeadersRead`; body streamed through a
    hard byte cap; a `Content-Length` above the cap fails **before body consumption**; missing or
    lying length is capped **while streaming**; **exactly the cap is accepted; cap+1 is rejected**;
    chunked oversized content is rejected without buffering the entire body; raw JWKS content never
    appears in exceptions or logs; cancellation and the **10 s** `HttpClient` timeout remain
    effective.
  - **F-12 no redirects:** the dedicated `GoogleJwks` `HttpClient` handler is configured
    `AllowAutoRedirect = false` (hard-coded, not re-enableable by configuration); a redirect response
    is not followed and **fails closed** with a sanitized stable error.
- **Safe-disabled** when not configured / invalid JWKS configuration.

## iat and replay policy

`iat` required + numeric + not-future + **maximum age** + `exp`/`nbf` + bounded skew + `sub`/email
bounds + single-flight JWKS. `auth-login` rate limiting. **No duplicate account creation under
concurrency.** Old pending sessions cannot survive safe linking (see below). **Raw-token replay is
not independently tracked.**

### NONCE DECISION (approach B — documented known residual risk)

**No server-issued single-use nonce flow.** Google's **rendered button** (not One Tap) is used;
**`auto_select` is not enabled; `google.accounts.id.prompt` (One Tap) is never called; no
client-only nonce is invented** (a client-generated nonce would NOT be replay protection).
`google.accounts.id.disableAutoSelect()` is called on sign-out. The PR deliberately does not claim
nonce protection. **Residual risk:** a stolen, still-valid, unexpired Google ID token could be
replayed within its (≤1 h + skew) lifetime; this is bounded by **`iat` max age + `exp` + 2-min
skew + `auth-login` rate limiting + `email_verified` + account checks + no auto-select**, but **not
eliminated.**

**Future hardening (approach A, separate reviewed PR, NOT implemented):** server-issued,
short-lived, **single-use nonce** issued before rendering, bound in `initialize({nonce})`, and
validated + atomically consumed server-side, if product policy requires eliminating replay. This is
documented as a known residual risk, not silently claimed as protected.

## ACCOUNT-LINKING SECURITY (fail-closed)

Before modifying anything, capture pre-link state (no secrets logged): **wasEmailConfirmed,
wasPendingVerification, hadPassword, active refresh sessions, organization memberships, existing
external logins.** Never accept Google claims for tenant/org/role/CompanyId/PlatformAdmin; never
change roles/tenant/PlatformAdmin; **`GOOGLE_ACCOUNT_MISMATCH`** if a different Google `sub` is
already linked to the account; normalized email lookup; `sub` authoritative after linking; no
duplicate account creation under concurrency.

1. **Existing ACTIVE + VERIFIED account** (`EmailConfirmed` + `!RequiresEmailVerification` +
   `Active`): may link Google **after `GOOGLE_ACCOUNT_MISMATCH` checks**; **preserve existing
   password**; **preserve authorized memberships**; issue a **normal new** session-bound Urbanova
   session; no role/tenant/PlatformAdmin change.
2. **PENDING or UNVERIFIED account found by email** (`!EmailConfirmed || RequiresEmailVerification ||
   PendingVerification`): **fail-closed account-linking policy.**
   - **If any pre-existing organization membership exists** (e.g. current-main `register-with-company`
     creates an **active Owner** membership + owned company + attacker-controlled password for an
     **unverified** account) **or a company link exists**, **current repository evidence cannot prove
     it is safe** ⇒ **FAIL CLOSED** `403 GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY`; **no activation,
     no linking, no password change, no session; membership untouched.** **OWNER DECISION REQUIRED:**
     an approved recovery path (e.g. complete email verification first / admin revocation of the
     unverified membership + company + credentials, then re-link) — **no automatic membership
     migration is invented.** (Requirement: "either remove/revoke untrusted pending memberships or
     refuse automatic linking until an approved recovery path exists"; evidence can't prove safe ⇒
     fail closed; "do not guess a membership migration policy".)
   - **Safe transition when there is NO pre-existing membership and NO company link:** **do not
     preserve pre-existing password credentials — remove the old password before activation;**
     **revoke EVERY existing refresh-token session;** **consume/invalidate pending
     email-verification tokens + OTP challenges + password-reset tokens;** activate verified email;
     link Google; issue a NEW session; **nothing can grant membership/role/CompanyId/PlatformAdmin;
     no unverified membership becomes trusted.**
3. **Newly created Google user:** **no password; active verified email; Google linked by `sub`;
   NO company; NO organization membership; NO role; NOT PlatformAdmin; ordinary authorization only.**

### Attack prevention

Attacker pre-registers victim email with attacker-owned password → victim signs in with verified
Google ⇒ **attacker-owned password is not preserved** (removed) **and attacker's old refresh
sessions are revoked** (and access tokens die via `ValidateLiveSessionAsync` live-`sid`); pending
verification tokens + OTP invalidated; **attacker organization membership cannot become trusted**
(unverified pending membership ⇒ fail closed); **active verified user password remains valid**
after legitimate linking. `RegisterWithCompany`-created pending accounts are **fail-closed**.

### Old-session safety

Pending/unverified safe transition **revokes all old refresh sessions before issuing the Google
session**. **Access-token acceptance still depends on `ValidateLiveSessionAsync` + live `sid`.**
Regression tests demonstrate old access tokens + old refresh tokens are rejected. (As on current
main, `ValidateLiveSessionAsync` is the source of truth.)

## PASSWORDLESS behavior

- Newly created Google users are **passwordless**; **password login returns 401 `INVALID_CREDENTIALS`.**
- **`PASSWORD_NOT_SET`** for `ChangePasswordAsync` (AccountController `/api/auth/change-password`
  remains authoritative) for passwordless accounts; **no lockout side effects.** (On current main,
  `users.ChangePasswordAsync` would otherwise return a misleading `PasswordMismatch`.)
- **Forgot/reset can establish a password safely.** `ResetPasswordAsync` (current-main transactional,
  rate-limited, race-safe, token-consuming, sibling-invalidating, refresh-revoking) **only removes an
  existing password when one exists**; passwordless accounts proceed to `AddPasswordAsync`. After
  reset, password login works alongside Google. **ResetPasswordAsync is NOT imported wholesale;**
  current-main reset behavior preserved. `PASSWORDLESS` Google users remain Google-linked.
- **`Google` external login is preserved** on password reset / password change; passwordless
  transition clears password but keeps Google `sub` link; no `Google` link is removed.

## SESSION & REFRESH-TOKEN behavior (unchanged)

`IssueTokensAsync` — existing Urbanova **session-bound JWT + rotating refresh session**;
`Jwt` issuance unchanged; **`Jwt:Key` isolation preserved**; `sid`; refresh rotation + reuse
detection; `ValidateLiveSessionAsync`; logout revokes; change-password / reset revoke refresh
sessions; **access-token acceptance requires live `sid`.** No Google token is ever stored as an
Urbanova session. Frontend `api.googleLogin` uses the **existing** `writeSession(toSession(...))`
storage; **frontend never persists the Google token**; `signOut` retained + `disableAutoSelect`;
`/api/auth/logout` unchanged.

## TENANT & AUTHORIZATION verdict

Google Sign-In **cannot bypass** effective account status, lockout, `ValidateLiveSessionAsync`,
organization membership, project ownership, `MustOwn*`, `MustEdit*`, `MustView*`, PlatformAdmin
restrictions, AnalysisJob ownership. **Not trusted from Google:** hosted domain (`hd`), Google
profile role, Google tenant/company claims, frontend-supplied organization, frontend-supplied admin
state, `sub`-injected authorization. **No organization/role is created from Google claims.** **No
AnalysisJob / B5 / E1 / E2 / PR-1A / quarantine / CORS change.** PR-1A quarantine intact;
`LegacyWorkflowBridge=false`; `QuarantineMiddleware`; CORS allow-list intact; backend CSP intact;
no wildcard; `AiEngine:BridgeKey` / `AiEngineService:ServiceKey` / `Jwt` isolation intact; no
migration.

## AUDIT (no secrets)

`GOOGLE_LOGIN_SUCCEEDED` / `GOOGLE_LOGIN_FAILED` via `IAuditLogService`, best-effort (never masks
outcome), **traceId**, outcome. Recorded: **success/failure; newUser vs existingUser; linkedByGoogleSubject
vs linkedByEmail; wasUnverified; wasEmailConfirmed; wasPendingVerification; hadPassword;
passwordRemoved; sessionsRevoked; activeRefreshSessions; organizationMemberships; existingExternalLogins;
membershipPolicy; stable errorCode.** **NOT logged:** `idToken`, Google `sub`, raw claims,

**F-07 canonical semantics.** ONE canonical pre-link expression is used for both `wasUnverified`
and `wasPendingVerification`, shared by branching, subject-mismatch, fail-closed and success audit:
`wasEmailConfirmed` = `EmailConfirmed`; `wasPendingVerification` =
`RequiresEmailVerification || Status==PendingVerification || insideStatus==PendingVerification`
(effective in-transaction status); `wasUnverified` = `!wasEmailConfirmed || wasPendingVerification`.
`activeRefreshSessions` = **unrevoked AND unexpired** sessions before transition;
`sessionsRevoked` = number of **unrevoked AND unexpired** sessions **actually revoked** during this
transition (no separate divergent metric; `sessionsRevoked == activeRefreshSessions` for the pending
safe transition; `0` for active-verified linking, fail-closed, and subject mismatch).
`email_verified`, email-verified-ness, nonce, JWKS content, third-party exception payloads, any
secret. (Google `sub`/email are not added to Google audit metadata.)

## CSP / DEPLOYMENT requirements (production frontend host)

Backend API CSP (`default-src 'none'; frame-ancestors 'none'`, no weakening) and CORS allow-list
are **unchanged**. **The PRODUCTION FRONTEND host** must serve the app with a CSP that **adds
(without wildcards)** exactly what Google Identity Services needs; do **not** weaken other
directives. **This repository does not own/enforce frontend-host CSP in code** (nginx has none; host
e.g. Vercel/platform-managed) — set it on the hosting platform; **nothing below is fabricated as
repository enforcement.** Required additions (no `*`, no wildcard `script-src`, no wildcard
origins):

- **`script-src`**: `https://accounts.google.com` (plus your own app origin `'self'`).
- **`frame-src`**: `https://accounts.google.com`.
- **`connect-src`**: your **.NET API origin** (e.g. `https://api.urbanova.example`, or `'self'`
  when proxied); Google Identity Services connectivity **where required** (e.g.
  `https://accounts.google.com`); no wildcards.
- **.NET API origin** allowed (CORS allow-list entry; CSP `connect-src`); no wildcard CORS.
- **Required Google assets/images**: allow `img-src` for Google button logos/avatars from **exact**
  Google asset hosts your deployment uses (e.g. `https://www.gstatic.com`, `https://accounts.google.com`,
  plus the exact Google user-content host serving profile images); **no wildcard `*`;** `data:` only
  if your app already needs it. GIS renders Google-branded assets from Google hosts.
- **`style-src`**: GIS may inject styles; allow `'self'` + `'unsafe-inline'` only if already used;
  `https://accounts.google.com` as needed. **`base-uri`/`form-action`/`object-src`** unchanged.
- **No Google client secret** in any frontend/backend config; only public `VITE_GOOGLE_CLIENT_ID`
  + backend `GoogleAuth:ClientIds`. **No production mock.**
- `VITE_GOOGLE_CLIENT_ID` (frontend) must match a `GoogleAuth:ClientIds` entry; add the production
  frontend origin to the API **CORS allow-list** (`Cors:AllowedOrigins`); **no wildcard**.

## Frontend behavior

- `GoogleSignInButton` (mode `signin`/`signup`; "Sign in with Google"/"Sign up with Google";
  **Continue with Google**), **hidden when no client ID**, **loading + failure states accessible**
  (`aria-busy`, `role="status"`, `role="separator"`, `role="alert"` upstream), **failed script load
  can retry**, **single Google script load**, **no duplicate initialization per client ID**,
  **latest handler deterministic**, `disableAutoSelect`, **no One Tap, no `auto_select`, no client
  secret, no Python, no production mock.**
- `api.googleLogin({idToken, remember})` → `send('/api/auth/google', {body:{idToken}})` →
  `writeSession(toSession(...))`. **No Google token stored/logged.** `remember` maps to existing
  localStorage/sessionStorage Urbanova session choice (**unchanged**). No `/api/v1` alias. No
  historical change-password API. `api.signOut` retained + `disableAutoSelect`.
- Existing login/register/company flows unchanged.

## Nonce / One Tap

No One Tap; no `auto_select`; no client-only nonce; nonce replay not claimed. See NONCE DECISION.

## Remaining security risks

1. **Replay within token lifetime** (no nonce; approach B). Bounded by iat/max-age/exp/skew/rate
   limit; documented residual.
2. **JWKS availability** — JWKS endpoint outage ⇒ `GOOGLE_TOKEN_INVALID`/503; cached keys used
   within TTL; controlled refresh; fail-closed.
3. **CSP is platform-owned** for the frontend host; not repository-enforced.
4. **Pending-with-membership** accounts are **fail-closed**; an **approved recovery path**
   (email-verify + admin cleanup of unverified membership/company/credentials) is an **owner
   decision**; no automatic membership migration is guessed.
5. **Access-token lifetime** — revoked sessions invalidate on next request via `ValidateLiveSessionAsync`
   (already issued access JWTs not separately revoked; consistent with current main). Refresh-token
   revocation on safe pending transition prevents re-issuance.
6. **Existing external logins** are preserved; only Google `sub` is added; no other provider changed.


## DEFERRED POLICY FOLLOW-UPS (intentional; NOT changed in this hardening change)

### F-09 - active verified password preservation (owner policy decision required)

Approved behavior kept: an **active and verified** account matched by email **preserves its current
password** when linking Google; no forced password reset and no notification are added in this change.
PRODUCT/SECURITY FOLLOW-UP: an **owner policy decision** is required on whether accounts that are
active+verified but attacker-influenced should trigger a forced password reset or notification on
Google linking. Documented only; no behavior change here.

### F-10 - already-linked account later unverified with membership (fail closed; manual recovery)

Kept fail-closed behavior: an **already Google-linked account that is LATER unverified while holding
membership/company state** is treated as pending/unverified and **fails closed**
GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY (403); no activation, no linking change, no password
change, no session, membership untouched. No automatic recovery workflow is invented.
RECOVERY REQUIREMENT (owner): an approved recovery path must be defined and executed (e.g. re-verify
email; admin revocation of the untrusted membership + company link + pre-existing credentials; then
re-link Google) before such an account can sign in. Documented only; no automatic membership
migration is guessed.