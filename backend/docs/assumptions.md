# Temporary MVP Assumptions (must be replaced after validation)

Every item below is a **configurable placeholder**, never hard-coded in domain logic.
Each is bound via `IOptions<T>` and stamped `IsEstimated` / `EvidenceLevel.Assumption`
where it surfaces in analysis output.

| # | PRD unresolved | MVP default (`appsettings.json`) | Replace with |
|---|---|---|---|
| 1 | File format | `GeoJsonFileProcessor` + generic reject-all-else stub | Validated CAD/BIM parser |
| 2 | Heat metric | `LandSurfaceTempProxy` | Validated metric |
| 3 | Heat units | `Celsius` | Validated units |
| 4 | Heat thresholds | Acceptable &lt;30, Moderate 30–35, Problem &gt;35 | Engineered thresholds |
| 5 | Classification rules | 3-class rule in `Classification:` section | Validated rule set |
| 6 | Scenario params | `ScenarioParameters` catalog: `vegetationCoverPct` (% 0–100), `albedo` (0–1), `shadingPct` (% 0–100), `MaxParameters: 3`; PRD snake_case names (`building_orientation`, `green_area`, `shading`) are aliases only | Final param schema + canonical key names |
| 7 | Recommendation confidence | `null` unless `Validated/Calculated`; else warning | Defined confidence model |
| 8 | Cost source | `AppData/pricing/mvp-prices.json`; missing → `Unavailable` | Reliable price feed |
| 12 | Evidence references | `RecommendationRules` seed cites MVP placeholder references | Real engineering rules + scientific sources |
| 13 | Cost quantity | Omitted quantity derived from analyzed polygon area (m²) when backed by geometry | Validated quantity-takeoff rules |
| 14 | Recommendation/comparison feasibility | Recommendation feasibility is an MVP heuristic (High/Medium/Low bands on intervention magnitude under the vegetation rule; temporary threshold edges); it is not validated technical, financial, regulatory, or construction feasibility and is independent of later cost estimates. Comparison feasibility stays Unavailable until a methodology is approved | Validated feasibility methodology |
| 9 | Report format | JSON canonical + simple HTML renderer; no PDF | Defined format |
| 10 | User roles | Owner-only; `Role` claim parsed but unenforced | Final RBAC |
| 11 | Analysis validation | Deterministic re-run (`InputHash` match); external = `PendingValidation` | Validation protocol |
| 15 | Registration contact fields | `phoneNumber` optional (stored on the Identity `PhoneNumber`); no SMS/phone verification — the only challenge is the existing single-use email token (VULN-004) | Verified contact-field policy |
| 16 | LinkedIn profile | `linkedIn` optional; shape-checked HTTPS LinkedIn personal profile URL only — no OAuth, no external lookup and no ownership verification; stored on `Users.LinkedInUrl` in canonical form and returned only by `GET /api/auth/me` | LinkedIn identity verification (separate PR, if adopted) |
| 17 | Company location | Structured `country` + `city` (+ optional `address`) only; no free-text location field | Address validation / geocoding |
| 18 | Registration value catalogs | Offered role/company-type/industry lists per `docs/api.md`; legacy `Engineer` and `Architecture & Engineering` stay accepted, never offered and never remapped; `Other` is a closed value with no free-text companion | Final taxonomy + legacy retirement (PR 7) |
| 19 | Plans / subscriptions / billing | Not implemented — no plan, subscription, billing or entitlement fields, endpoints or types exist (registration profile PR only) | Product decision |
| 20 | Email OTP challenge | 6 ASCII digits, 10-minute lifetime, 5 wrong attempts per issued code (5th invalidates), 60-second resend cooldown, at most 5 issuances per rolling hour per account (the registration-issued OTP is issuance 1 of the five), one active code per account. Coexists with the 24-hour link: whichever verifies first invalidates the other channel (link row kept for audit). All limits are bound via `EmailVerification` options | Final challenge policy / MFA decision |
| 21 | Verification email language | English-only MVP text (registration: OTP + fallback link; resend: OTP only); no localization framework, no per-user culture preference | Localized templates |
| 22 | Password-recovery mechanism | Strong opaque link, not OTP/SMS and not an Identity reset token: 32 CSPRNG bytes Base64Url-encoded, only lowercase SHA-256 hex stored, 30-minute lifetime, single use, at most one open token per account, 60-second cooldown and 5 issuances per rolling previous hour. Bound via `PasswordReset` options | Final recovery policy / account-security review |
| 23 | Password-reset URL | Frontend link built from `PasswordReset:UrlTemplate` with exactly one `{token}` in the fragment. Committed default is Development-only loopback HTTP; a deployment must explicitly provide an absolute HTTPS template or startup fails. The token is never placed in a query string or committed as a production URL | Final frontend route + deployment secret/config review |
| 24 | Password-reset email delivery | Reuses the in-process unbounded `IEmailQueue`/`EmailDispatchService`; one send attempt, no outbox, retry, or guaranteed delivery. Enqueued only after the issuance transaction commits; delivery failures are logged with masked recipient and constant subject only | Transactional outbox / provider webhooks |
| 25 | Password-reset throttling | Per-IP fixed-window limits are in-memory and keyed only by `RemoteIpAddress`: forgot 5/hour/IP and reset 10/minute/IP, `QueueLimit = 0`. No forwarded-header trust or distributed limiter is present | Distributed / edge rate limiting |
| 26 | Password-reset token cleanup | Consumed, invalidated and expired rows are retained for audit/rate accounting; there is no cleanup job, account-deletion cascade or outbox/retry worker in PR3 | Retention policy + cleanup job |
| 27 | Password-reset session boundary | Reset issues no access/refresh token or cookie. All active refresh tokens are revoked atomically, but existing access JWTs are not version-checked and may remain valid until their current expiry (at most 30 minutes) | Token-version / SecurityStamp validation design |
| 28 | Password-reset localization and history | Reset email/response text is English-only; no password history, reuse prevention, MFA step-up, SSO, billing or account-deletion behavior is introduced | Product decision |
