# Environment & Configuration (Phase 3)

| Key | Source | Phase used | Notes |
|---|---|---|---|
| `ConnectionStrings__UrbanovaDb` | env / user-secrets | 2+ | SQL Server. Dev default in `appsettings.Development.json` (LocalDB). Never commit prod value. |
| `Jwt__Key` | env / user-secrets | 3+ | 256-bit+ secret. Empty in repo by design. Development without a key uses an ephemeral session key (warning at startup — tokens die on restart); non-Development without a key fails fast. |
| `Jwt__Issuer` / `Jwt__Audience` | appsettings | 3+ | Defaults `urbanova` / `urbanova-api`. |
| `FileStorage__RootPath` | appsettings | 5+ | Default `AppData/uploads` (git-ignored). |
| `ArtifactStorage__Provider` | appsettings / env | B5 | Binary artifact provider. `Local` (default) is the only enabled adapter. `S3` is scaffolding only and fails closed at startup until the adapter lands. |
| `ArtifactStorage__LocalRootPath` | appsettings / env | B5 | Local artifact root, default `AppData/artifacts` (git-ignored; mount a persistent volume in containers). |
| `ArtifactStorage__MaxObjectBytes` | appsettings / env | B5 | Measured per-artifact size limit in bytes (default 52428800 = 50 MB; range 1 byte–5 GiB). |
| `ArtifactStorage__AllowedContentTypes__0`, `__1`, … | appsettings / env | B5 | Exact media types or subtype wildcards (`image/*`). `*/*` is rejected. Defaults cover analysis JSON, reports, OCR text, images and exported documents. |
| `ArtifactStorage__S3__BucketName` / `Region` / `ServiceUrl` / `UsePathStyle` / `Prefix` | appsettings / env | B5 (future) | Shape-only settings for the S3-compatible adapter scaffold. No credentials belong here; use the deployment credential chain. Selecting `Provider=S3` fails closed in B5. |
| `Email__Provider` | appsettings / env | 3.x | `None` \| `Smtp` \| `FileDrop`. Non-Development must use `Smtp` (startup fails fast otherwise); `FileDrop` is Development-only (git-ignored `AppData/mail` drop). Development defaults to `FileDrop`. |
| `Email__FromAddress` / `Email__FromName` | appsettings / env | 3.x | Sender identity for verification emails. Defaults `no-reply@urbanova.local` / `Urbanova`. |
| `Email__Smtp__Host` / `Email__Smtp__Port` / `Email__Smtp__UseStartTls` | appsettings / env | 3.x | Required when `Email__Provider=Smtp` (startup fails fast when the host is empty). Port default 587, STARTTLS default on. |
| `Email__Smtp__Username` / `Email__Smtp__Password` | user-secrets / env | 3.x | SMTP credentials — never commit. Omit for unauthenticated relays. |
| `Email__DropPath` | appsettings | 3.x | Development file-drop folder, default `AppData/mail` (git-ignored). |
| `EmailVerification__TokenLifetimeHours` | appsettings | 3.x | Single-use verification-token lifetime; default 24. |
| `EmailVerification__UrlTemplate` | appsettings | 3.x | Link template embedded in the verification email; `{token}` is substituted with the raw single-use token. Placeholder default until the frontend verification route exists. |
| `EmailVerification__OtpHashKey` | user-secrets / env | PR2 | HMAC-SHA256 pepper for the 6-digit OTP; at least 32 UTF-8 bytes. No committed production default: non-Development fails fast when missing/weak; Development uses an ephemeral per-process key when unset (warning at startup — outstanding codes die on restart). |
| `EmailVerification__OtpLifetimeMinutes` | appsettings | PR2 | OTP lifetime in minutes; default 10. |
| `EmailVerification__OtpMaxAttempts` | appsettings | PR2 | Wrong attempts per issued OTP before it is invalidated; default 5 (the 5th wrong attempt invalidates the code). |
| `EmailVerification__OtpResendCooldownSeconds` | appsettings | PR2 | Minimum seconds between OTP issuances for one account; default 60. |
| `EmailVerification__OtpMaxIssuancesPerHour` | appsettings | PR2 | Rolling-hour OTP issuance cap per account; default 5. |
| `PasswordReset__TokenLifetimeMinutes` | appsettings | PR3 | Single-use password-reset link lifetime; default/approved 30 minutes. Must be greater than zero. |
| `PasswordReset__CooldownSeconds` | appsettings | PR3 | Minimum seconds between allowed reset-link issuances for one account; default/approved 60. Zero disables only the cooldown, not the hourly cap. |
| `PasswordReset__MaxIssuancesPerHour` | appsettings | PR3 | Rolling previous-hour issuance cap per account; default/approved 5. Must be greater than zero. |
| `PasswordReset__UrlTemplate` | appsettings / env (production) | PR3 | Frontend reset-link template with exactly one `{token}` placeholder, placed in the URL fragment and never the query string. The committed default (`http://localhost:5173/reset-password#token={token}`) is Development-only. Development permits HTTP only for a loopback host. Non-Development fails fast unless an explicit absolute HTTPS URL is supplied, and also fails on a missing/malformed/query-token/credential-bearing template. Set `PasswordReset__UrlTemplate` for the deployed frontend; no production URL is committed. |
| `Invitations__TokenLifetimeDays` | appsettings | Module 1 | Organization-invitation lifetime in days; default/approved 7. Must be greater than zero. |
| `Invitations__UrlTemplate` | appsettings / env (production) | Module 1 | Frontend invitation-link template with exactly one `{token}` placeholder in the URL fragment (hash route). The committed default (`http://localhost:5173/#/accept-invite?token={token}`) is Development-only. Development permits HTTP only for a loopback host. Non-Development fails fast unless an explicit absolute HTTPS URL is supplied, and also rejects malformed, query-token or credential-bearing templates. Set `Invitations__UrlTemplate` for the deployed frontend; no production URL is committed. |
| `ASPNETCORE_ENVIRONMENT` | env | 1+ | `Development` enables `/swagger` + `/swagger/v1/swagger.json`. |
| `Cors__AllowedOrigins__0`, `__1`, … | appsettings / env | 3.x+ | Origins allowed to call the API from a browser. Development allows every `localhost`/`127.0.0.1` origin (the Landing Page's static dev server) without configuration; non-Development deployments that are not same-origin must list the site's origins here (empty = no cross-origin browser access). |
| `AiPipeline__Mode` | appsettings / env | PR1 | Server-owned Python execution mode: `Proxy` (default; no satellite COG pixels, no credentials) or `Satellite` (full pixel path). Validated at startup; never accepted from the public request. Captured on each queued job; execution remains outside this increment. |
| `AiPipeline__CloudCoverMax` | appsettings / env | PR1 | Server-owned maximum satellite cloud cover percentage (0–100 inclusive, default 20). Validated at startup; maps to Python `config.cloud_cover_max`. |
| `AiPipeline__HotspotPercentile` | appsettings / env | PR1 | Server-owned TRI hotspot percentile (50–99 inclusive, default 85). Validated at startup; maps to Python `config.hotspot_percentile` (the current runner still reads its own environment setting). |
| `AiPipeline__HotspotMinTri` | appsettings / env | PR1 | Server-owned minimum TRI for a hotspot (0–1 inclusive, default 0.50). Validated at startup; maps to Python `config.hotspot_min_tri`. |
| `AiPipeline__HttpMaxRetries` | appsettings / env | PR1 | Server-owned retry cap (0–10 inclusive, default 3). Configuration only: no HTTP client or retry loop is implemented in PR1. |
| `AiPipeline__HttpTimeoutSeconds` | appsettings / env | PR1 | Server-owned per-request timeout in seconds (finite, greater than zero; default 30). Configuration only: no transport is implemented in PR1. |
| `AiEngineService__Enabled` | appsettings / env | E1 | Enables the private AI Engine service boundary (health/readiness probes). Default `false` — there is no default external host and no committed service key. |
| `AiEngineService__BaseUrl` | appsettings / env | E1 | Absolute `http(s)` URL of the AI Engine service; may carry a path-base (`https://engine.example.com/base` serves `/base/internal/*`). Mandatory when `Enabled=true`; never carries credentials, a query or a fragment; HTTPS outside Development, HTTP loopback (`localhost`, `127.0.0.1`, `::1`) in Development only. Validated at startup. |
| `AiEngineService__ServiceKey` | user-secrets / env | E1 | Dedicated service key sent as `X-Service-Key` on readiness requests only (never on health). Minimum 32 characters. Mandatory when `Enabled=true`. No fallback to `Jwt__Key` or the legacy `AiEngine:BridgeKey`. Never committed; see `docs/AI_ENGINE_SERVICE_E1_BASELINE.md`. |
| `AiEngineService__ProbeTimeoutSeconds` | appsettings / env | E1 | Probe timeout in seconds (finite, 0.5–300 inclusive; default 10). |
| `AiEngineService__MaxResponseBytes` | appsettings / env | E1 | Probe response-size cap in bytes (integer, 65536–8388608 inclusive; default 1048576 = 1 MiB). |
| `AnalysisWorker__Enabled` | appsettings / env | URB-JOB-006 | Enables the hosted claim/lease coordinator. Default `false`; the disabled path creates no database scope. Enabling it claims/renews jobs but does not execute the Pipeline. |
| `AnalysisWorker__PollIntervalSeconds` | appsettings / env | URB-JOB-006 | Seconds between claim cycles (default 5, range 1–300). |
| `AnalysisWorker__LeaseDurationSeconds` | appsettings / env | URB-JOB-006 | Claimed lease lifetime in seconds (default 120, range 3–3600); must be at least three times the poll interval. |
| `AnalysisWorker__BatchSize` | appsettings / env | URB-JOB-006 | Maximum jobs claimed per cycle and maximum concurrently held leases (default 10, range 1–100). |
| `Serilog:*` | appsettings | 1+ | Console sink in Phase 1; file/sink hardening later. |

`AiPipeline` contains no credentials, file paths or output locations. Pipeline credentials belong
to the future Python runner deployment and must be supplied through its own secret mechanism, not
through the Backend request or these committed options.

Secrets: `dotnet user-secrets init --project src/Urbanova.Api` then
`dotnet user-secrets set "Jwt:Key" "<256-bit>" --project src/Urbanova.Api` and
`dotnet user-secrets set "EmailVerification:OtpHashKey" "<256-bit>" --project src/Urbanova.Api`.
For SMTP delivery also set `Email:Smtp:Username` / `Email:Smtp:Password` (with
`Email:Provider=Smtp`) — same mechanism, never in committed files.
