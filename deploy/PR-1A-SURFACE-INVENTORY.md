# PR-1A — Product Surface Inventory

**Repository:** Urbanova
**Baseline:** `08406314786d3a6927f2e3cf1d3213442a1b1f0a` (`main`, frozen for PR-1A)
**Purpose:** record every existing product surface at the frozen baseline, state what PR-1A does to
it, and name the replacement that must exist before the legacy surface is removed.

PR-1A **quarantines** surfaces; it does not delete data paths. A quarantined surface keeps its
code, its tables and its history, answers `404` before authentication or any outbound call, and is
hidden from OpenAPI. Re-enabling one requires an explicit configuration switch **and** the
dedicated transport settings validated at startup.

## 1. Quarantined in PR-1A

| Surface | Route(s) | Auth at baseline | PR-1A state | Replacement / owner |
|---|---|---|---|---|
| Raw AI proxy | `GET /api/ai/meta`, `POST /api/ai/analysis-runs/{runId}/insights\|ask\|chat` | mixed (meta anonymous) | Disabled (`Integration:Surfaces:RawAiProxy=false`), 404, hidden from OpenAPI | Private engine service + typed .NET client (blocked by AI upstream; PR-05/PR-06) |
| Detective proxy | `GET /api/detective/catalog`, `POST /api/detective/trend`, `POST /api/detective/map`, `GET /api/detective/validation` | anonymous | Disabled (`Detective=false`), 404, hidden from OpenAPI | Not in Release 1. Any future Detective capability must be a reviewed .NET feature, never an anonymous proxy |
| Public workflow bridge | `GET\|POST /api/workflow-public/{**path}` (including `detective/suggest`) | anonymous | Disabled (`LegacyWorkflowBridge=false`), 404 | None in Release 1; the product must not depend on it |
| Workflow UI bridge | `GET /api/workflow-ui/{asset}` | anonymous | Disabled, 404 | Embedded engine UI is retired with the bridge (report 07) |
| Generic workflow proxy | `GET\|POST\|PATCH\|PUT\|DELETE /api/workflow/{**path}` | authenticated | Disabled, 404 | Durable job path `POST /api/v1/analysis/run` + .NET-owned product APIs |
| Scientific project sync (1A.9) | `POST /api/projects/{id}/scientific/sync` | authenticated | Disabled, 404, hidden from OpenAPI; `Project.ScientificProjectId` stays unused | No replacement: demo data is re-created rather than migrated (report 02 Q-09) |

## 2. Preserved product surfaces (regression scope)

| Area | Representative route(s) | PR-1A action |
|---|---|---|
| Authentication | `POST /api/auth/register`, `login`, `refresh`, `verify-email`, `verify-email/otp`, `resend-verification`, `forgot-password`, `reset-password`, `GET /api/auth/me` | Unchanged |
| Account security | `POST /api/auth/change-password`, `logout`, session list/revoke | Unchanged |
| Companies | `/api/companies` CRUD | Unchanged |
| Organizations | `/api/organizations/*` (members, invitations, roles, transfer, audit) | Unchanged |
| Projects | `/api/projects` CRUD, members, readiness | Unchanged |
| Files | `/api/projects/{id}/files`, `/api/files/{id}` validate / extract-geometry / delete | Unchanged (upload types unchanged in PR-1A) |
| Native analysis (Module 5) | `POST /api/projects/{id}/analysis`, `GET /api/analysis/{runId}`, `GET /api/projects/{id}/analysis`, readiness, `/api/analysis/types` | Unchanged — legacy synchronous HeatV01 remains, frozen |
| Durable job path | `POST /api/v1/analysis/run`, `GET /api/v1/analysis/status/{jobId}`, `GET /api/v1/analysis/result/{jobId}` | Unchanged — no executor added in PR-1A |
| Scenarios | `/api/projects/{id}/scenarios`, `/api/scenarios/{id}`, `/api/scenarios/{id}/analyze` | Unchanged |
| Module 6 comparison | `GET /api/projects/{id}/comparison` | Unchanged |
| Recommendations | `GET /api/projects/{id}/recommendations` | Unchanged |
| Cost estimates | `/api/projects/{id}/cost-estimates`, `/api/cost-estimates/{id}` | Unchanged |
| Reports and export | `POST /api/projects/{id}/reports`, `GET /api/reports/{id}`, `GET /api/reports/{id}/file` | Unchanged — JSON default, PDF still deferred |
| Feedback (Module 10) | `/api/projects/{id}/feedback`, `/api/feedback/{id}`, summaries, status, evaluation approval | Unchanged |
| Settings | `GET /api/settings`, `PUT /api/settings/{section}` | Unchanged |
| Platform admin | `/api/platform/organizations`, `/api/platform/accounts/{userId}/status` | Unchanged |
| Health / diagnostics | `/health/live`, `/health/ready`, `GET /api/system/info` | Unchanged |

## 3. Retirement order (not authorised in PR-1A)

1. Quarantine (this PR).
2. Instrument usage and move remaining consumers to a .NET-owned route.
3. Prove zero calls over a full test round.
4. Run the product regression suite.
5. Remove the proxy code and its configuration in a separate reviewed PR, with a data-path
   migration decision where any persisted state is involved.

Deleting the bridge or native-analysis **data paths** is explicitly out of PR-1A scope.

## 4. Known product impact of PR-1A (approved, temporary)

The React product currently calls the quarantined surfaces directly. Until the replacement screens
land (PR-17), these frontend consumers will receive `404`:

| Frontend consumer | Calls | User-visible effect |
|---|---|---|
| `frontend/src/api.js` (`detective.*`, `ai.*`) | `/api/detective/*`, `/api/ai/*` | Detective and AI insight/chat panels show their existing error state |
| `frontend/src/api.js` (`workflow`) | `/api/workflow-public/*`, `/api/workflow/*` | Project workspace actions that relay to the engine fail |
| `frontend/src/dashboard/EmbeddedWorkflow.jsx` | `/api/workflow-ui/index.html` | Embedded engine UI does not load |

This is the intended consequence of quarantine, not a regression: the surfaces were live security
risks and the product dependency was already identified in the audit. The product routes that
Release 1 keeps (auth, projects, files, settings, feedback, native analysis, scenarios, comparison,
recommendations, reports) are unaffected and are covered by the regression evidence.

## 5. Evidence hooks

- `backend/tests/Urbanova.UnitTests/QuarantineBoundaryTests.cs` — boundary and configuration rules.
- `backend/tests/Urbanova.UnitTests/WorkflowEngineCredentialTests.cs` — no JWT-key fallback, no default endpoint.
- `backend/tests/Urbanova.IntegrationTests/QuarantinedSurfaceTests.cs` — 404 for every quarantined route, OpenAPI exclusion, preserved product routes.
- `backend/tests/Urbanova.IntegrationTests/CorsTests.cs` — explicit allow-list.
- `deploy/check-secrets.mjs` — secret-scanning gate (`--self-test` proves detection).
