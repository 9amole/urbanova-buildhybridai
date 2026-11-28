# Security Policy

## Supported Versions

Only the latest commit on `main` is supported. This is an MVP codebase under active
development toward engineering validation (see `docs/assumptions.md`).

## Reporting a Vulnerability

Open a **private security advisory** on GitHub
(`Security` → `Advisories` → `New draft advisory`) rather than a public issue.
Include steps to reproduce, affected endpoints, and any relevant logs with secrets
redacted. Expect an initial response within 7 days.

## Known MVP Caveats (not vulnerabilities, but read before deploying)

- `src/Urbanova.Api/AppData/pricing/mvp-prices.json` contains **placeholder prices**,
  not market data. Missing codes yield `Unavailable`, never invented prices.
- Heat thresholds, classification bands, and scenario parameters are temporary MVP
  defaults pending engineering validation — see `docs/assumptions.md`.
- Rate limiting covers the anonymous auth endpoints only: `POST /api/auth/register` and
  `/api/auth/register-with-company` share 10 requests/min per IP, `/login` is 10/min per IP,
  and `/refresh` is 30/min per IP (fixed windows partitioned by remote IP; rejection is `429`).
  There is no global throttle and no rate limiting on authenticated endpoints; login also locks
  an account for 15 minutes after 5 consecutive failures. Per-IP limits do not bound an attacker
  rotating source IPs. `POST /api/auth/verify-email` is intentionally unthrottled — the token
  space is 256-bit and single-use.
- Email verification (VULN-004): accounts created by `register-with-company` cannot sign in
  until the single-use, 24 h verification token delivered by email is redeemed at
  `POST /api/auth/verify-email` (only the SHA-256 hash is stored; tokens are never logged or
  returned by any API response). Unverified sign-in answers exactly like invalid credentials,
  including lockout accounting, so registration cannot be probed for account existence.
  Delivery: SMTP outside Development (startup fails fast when unconfigured); Development uses a
  git-ignored file drop (`AppData/mail`). SMTP credentials (`Email__Smtp__Username/Password`)
  belong in user-secrets or environment variables only. There is no resend-verification
  endpoint yet — a lost verification email currently strands the account until a future resend
  flow. Login timing/lockout still separates unknown from known emails (separate, accepted
  residual — see `docs/security-review.md`).
- No upload antivirus scanning, console-only logging.
- JWT signing keys must be provided via user-secrets or environment variables
  (`Jwt__Key`, 256-bit+). Never commit secrets; the committed config ships an empty key.
