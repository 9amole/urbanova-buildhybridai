# AI Engine service — E1 baseline (pinned AI evidence, SHA 8d42852)

Baseline record for the E1 .NET integration increment. This document is the
source-of-truth summary for the **private** AI Engine service boundary; the executable
Python service and tests at commit `8d42852` are the source of truth and this record
documents the verified behavior (see the disagreement note below).

> **Final S20 baseline pointer:** the final authoritative S20 AI baseline is
> `df668ddfa1939705890c342ddf5a281d05b495d7`, published as
> `ghcr.io/urbanoova/urbanova-engine:sha-bf47420` (image source `bf47420`). This document remains
> the historical E1 **implementation** baseline at `8d42852`, and its fixture set under
> `Fixtures/AiEngine/8d42852/` is unchanged. The final set is pinned separately under
> `Fixtures/AiEngine/df668dd/`; see `AI_S20_FINAL_BASELINE.md`.
>
> **Final S20 compatibility addendum (2026-11-28):** the final `ready.json` contains eight checks,
> adding `filestore` to the historical seven. The response shape is unchanged and `checks` remains a
> free-form map, so the additive check parses without an E1 production change.
> `AiEngineReadinessProbeTests` now parses the final payload through the real probe client. See
> `AI_S20_E1_E4_COMPATIBILITY.md`.

## Baseline identity

- AI repository URL: <https://github.com/Urbanoova/urbanova-1.1>
- Full AI SHA: `8d428521c5ef418e8e7f5d7bf8880efc2b057dd3`
- Branch/main status at verification: `main` (and `origin/main`) resolve to
  `8d428521c5ef418e8e7f5d7bf8880efc2b057dd3`; the verification checkout was in detached HEAD
  at that same SHA (working tree clean at verification time).
- Verification date: 2026-11-25 (at HEAD `575232596dfa8f7917dfc5595e8c0588ef751383` of
  `feat/e1-ai-service-probes`, clean tree).

## Source-of-truth precedence

1. Executable Python service code and tests at commit `8d42852`
   (`urbanova/service/app.py`, `urbanova/service/auth.py`, `urbanova/service/errors.py`,
   `urbanova/service/ready.py`, `urbanova/service/models.py`, `urbanova/engine/contract.py`).
2. Committed JSON schemas and `service_openapi.json`.
3. Committed `examples/service` fixtures.
4. Integration documentation (e.g. `docs/INTEGRATION_CONTRACT.md`).

Disagreements are documented here and are resolved in favor of (1): executable behavior.

## Adopted routes

| Route | Method | Notes |
|---|---|---|
| `/internal/health` | `GET` | Liveness. **No key required.** Upstream path: `GET /internal/health` (`urbanova/service/app.py:93`). |
| `/internal/ready` | `GET` | Readiness. **Requires `X-Service-Key`.** Upstream path: `GET /internal/ready` (`urbanova/service/app.py:97`). |

The .NET client sends the same relative paths (`internal/health`, `internal/ready`) against the
configured `AiEngineService:BaseUrl`.

## Authentication behavior

- `GET /internal/health`: no `X-Service-Key` header is sent. (`urbanova/service/app.py:93`)
- `GET /internal/ready`: exactly one `X-Service-Key` header (`require_key`, `urbanova/service/auth.py:44`).
- Keys must contain at least 32 characters (`MIN_KEY_LENGTH = 32`, `urbanova/service/auth.py:15`).
- The .NET client sends exactly one configured active key on readiness.
- No fallback: the .NET options never read `Jwt:Key` or the legacy `AiEngine:BridgeKey`
  (see `AiEngineServiceOptionsValidator`), matching upstream behavior.

## Copied fixture manifest and hashes

Four files were copied byte-for-byte from the pinned AI repo into
`backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/8d42852/`; source and destination SHA-256
were verified equal at copy time (`manifest.json`; see that file for full records):

| File | Purpose (kind) | SHA-256 |
|---|---|---|
| `health.json` | Example `/internal/health` payload (mock snapshot) | `A1C8EC185A4F1B93F74AED79F0F15BF2E7D793C7C95C3ADE9BBCC1B4F168F067` |
| `ready.json` | Example `/internal/ready` 200 payload (mock snapshot) | `32064F5D70E73F443F057AFC8AEEB3593AA68598ED012DE11B5E66163E617F56` |
| `error.401.json` | Upstream 401 `ErrorBody` snapshot (error snapshot) | `160911CCB0361B47DC0601664B21822A6E0312D67124D21A5F41E398186C54CC` |
| `error.503.json` | Upstream 503 `not_ready` `ErrorBody` snapshot (error snapshot) | `322D8405AD72E5DFD33B474708F75BDED051257A8D35694FA36D1F3B32864346` |

## Known implemented error behavior

- Health on failure: no defined failure shape is returned as a 4xx beyond the status code.
- Readiness returns, per `urbanova/service/errors.py` (`CODES`) and `urbanova/service/app.py`:
  - 200 readiness payload (`ReadyResponse`: `status` + `checks`).
  - 401 `unauthorised` `ErrorBody` (missing/wrong key).
  - 503 `not_ready` `ErrorBody` when any required dependency fails
    (`out["status"] == "fail"` in `ready()`, `urbanova/service/app.py:105-107`).
  - `retryable=true` for `not_ready` (and for `busy`/`rate_limited`/`deadline`).
  - `Retry-After: 30` for `not_ready` (`RETRY_AFTER_S`, `urbanova/service/errors.py:26`).
  - `request_id` is set for every error response when provided.
- Error envelope (`ErrorBody`, `urbanova/engine/contract.py:344-355`):
  - `error.code` — Literal of `bad_json, unauthorised, not_found, job_running, too_large,
    unsupported_file, invalid_request, rate_limited, cancelled, internal, not_implemented, busy,
    not_ready, deadline` (`ErrorInfo.code`).
  - `error.message` — plain text.
  - `error.details` — list of `ErrorDetail{ loc: list[str|int], msg: str }`
    (`loc` is required-ish with default `[]`; `msg` is required).
  - `error.request_id` — string or null.
  - `error.retryable` — bool.

## Known mock-only behavior

- `URBANOVA_SERVICE_MODE=mock`: `/internal/ready` serves the `ready.json` example
  (`urbanova/service/app.py:99-101`).
- Work routes (below) only answer mock requests.

## Known documented-only behavior

- `service_openapi.json` (contract 2.0) documents the route/response surface that
  `service/app.py` implements. Not all of it is wired yet (see below).

## Live routes returning 501 (historical at `8d42852`; superseded at `df668dd`)

> At the final `df668dd` baseline all ten routes are live, including `POST /internal/v2/analyse`.
> The text below records the historical `8d42852` state only and must not be read as the final
> upstream behavior. See `AI_S20_E1_E4_COMPATIBILITY.md`.

In live mode at `8d42852`, the following routes returned 501 (`not_implemented`, via `not_yet`
in `urbanova/service/app.py`). **None are implemented or simulated in .NET (E1):**

- `POST /internal/v2/analyse`
- `POST /internal/v2/extract-plan`
- `POST /internal/v2/extract-rules`
- `POST /internal/v2/ai/insights`
- `POST /internal/v2/ai/ask`
- `POST /internal/v2/ai/chat`
- `POST /internal/v2/ai/what-if`
- `POST /internal/v2/report`

## Docker image absent (historical at `8d42852`)

The AI evidence repository contained no `Dockerfile` and no Docker Compose integration
at `8d42852`. The final S20 baseline publishes `ghcr.io/urbanoova/urbanova-engine:sha-bf47420`;
this .NET repository still adds no Python image or Compose integration for it.

## Timeout/cancellation/409 behavior incomplete (historical at `8d42852`)

> At `df668dd` live analyse implements the 14-minute analysis deadline, duplicate-job 409,
> live `busy`/`deadline`, and caller-disconnect cancellation. The .NET E3 taxonomy and timeout
> refresh remains deferred to PR-3; see `AI_S20_E1_E4_COMPATIBILITY.md`.

- At `8d42852`, 409 `job_running`, 429 `rate_limited`, 503 `busy` and 504 `deadline` were defined in
  the upstream error contract (`CODES`) but **no live work-route behavior** used them
  (all work routes returned 501). Live-work cancellation, duplicate-job handling and
  14-minute deadlines were therefore all unresolved upstream at that historical baseline.

## Upstream examples

The AI repo has 33 files under `examples/service/`; only the four listed above were copied in
E1. The other 29 were not validated in the previous audit environment; adoption of any of them
requires re-verification.

## Storage handshake

Unresolved in the AI evidence repository; it remains excluded from E1 entirely.

## Exact upstream paths used for adopted behavior

- `GET /internal/health`
- `GET /internal/ready`

All other upstream routes (and the `/internal/v2` live work routes) are excluded from E1.
