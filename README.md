# URBANOVA: hybrid AI for urban-heat and permit checks

**#BuildHybridAI 2026 · Web (Chrome) · Firebase AI Logic hybrid inference**

URBANOVA helps architects and urban planners in Egypt check a design early: heat on the site, shade, green space and
the permit conditions, with every number traced to its source. This edition adds **hybrid AI that keeps confidential
documents on the planner's device.**

- **Use it online:** https://urbanova-buildhybridai.web.app — sign in with Google, create a project, upload your own
  site boundary, plan (GeoJSON or DXF) and permit PDF, run the analysis and download the report. The backend and the
  engine run on AWS (`deploy/aws/`).
- **Try it without an account:** https://urbanova-buildhybridai.web.app/#/demo — the full 10-step workspace on case study NC-01 (recorded run)
- **Run the whole stack:** [RUN_LOCALLY.md](RUN_LOCALLY.md)
- **What existed before the contest and what we built during it:** [NOTICE.md](NOTICE.md)

## The problem

Planning permits in Egypt come as letters with conditions: maximum height, floors, coverage, setbacks, green space.
Planners have to read them, enter them and check the design against them. These letters, and the drawings, are
**unpublished client documents**. Sending them to a cloud AI is often not acceptable, so AI help is usually off the table.

## What hybrid inference changes

| Task | Where it runs | Why |
|---|---|---|
| **Read the permit letter** and turn it into planning rules | **On the device** (Gemini Nano via Chrome's Prompt API), `ONLY_ON_DEVICE` when the document is marked *Confidential* | The letter never leaves the browser: pdf.js reads it locally, Gemini Nano extracts the rules as structured JSON |
| **Explain the analysis** to the design team, answer questions | **On the device when available, Gemini in the cloud otherwise** (`PREFER_ON_DEVICE`) | Works on any machine; private and free where the device can do it |
| **The science** (satellite and climate data, shade, planning checks, options) | The URBANOVA engine | The AI never computes results; it only reads and explains them |

Every AI answer shows **where it ran** ("On device · private" or "Cloud · Gemini"), from the SDK's own `inferenceSource`.

**Guardrails, because a small model can make things up:**
- A rule from the permit is kept only if its **quote is really on the cited page** and its **value is in the quote**
  (`frontend/src/ai/permitReader.js`, `checkRules`). The planner still verifies every rule before it is used.
- An explanation may only use **numbers that are in the analysis**. Otherwise it is retried once with a short note, then
  refused (`frontend/src/ai/explainer.js`, `grounded`).
- A confidential request that did not run on the device is **discarded** (`frontend/src/ai/hybrid.js`, `generate`).

## How Firebase AI Logic is used (in the code)

| File | What it does |
|---|---|
| [`frontend/src/firebase.js`](frontend/src/firebase.js) | `initializeApp`; **App Check** (`ReCaptchaEnterpriseProvider`; debug provider in development); `getAI(app, { backend: new GoogleAIBackend() })`; **Remote Config** for the cloud model name, the privacy default and the routing threshold |
| [`frontend/src/ai/hybrid.js`](frontend/src/ai/hybrid.js) | `getGenerativeModel(ai, { mode: InferenceMode.ONLY_ON_DEVICE \| PREFER_ON_DEVICE \| PREFER_IN_CLOUD, onDeviceParams, inCloudParams })`; `initializeDeviceModel()` on the user's click with download progress; `generateContent()`; reads `response.inferenceSource` |
| [`frontend/src/ai/permitReader.js`](frontend/src/ai/permitReader.js) | Structured output on both paths: `promptOptions.responseConstraint` on the device, `responseJsonSchema` in the cloud |
| [`frontend/src/ai/explainer.js`](frontend/src/ai/explainer.js), [`evidence.js`](frontend/src/ai/evidence.js) | A ranked evidence pack sized for the on-device model (about 6.6k characters for NC-01) and the number check |
| [`frontend/src/engine/EngineWorkspace.jsx`](frontend/src/engine/EngineWorkspace.jsx) | The workspace UI: AI status panel (on-device model state, App Check state, on-device vs cloud counter), source badges |

## Architecture

```
React (Vite) ── Firebase AI Logic ──► Gemini Nano (on device) / Gemini (cloud)
   │                └─ App Check, Remote Config
   │  JWT
   ▼
.NET 10 API (SQL Server) ──┬─ bridge ──────────────────► URBANOVA engine, workflow API (:8000)
   accounts, projects      │   the full project workflow   projects · uploads · rules · readiness · scenarios ·
                           │                               analysis runs · results · insights/ask · compare · reports
                           └─ X-Service-Key, contract 2.0 ► URBANOVA engine service (:8080, stateless)
                               engine workspace             extract-plan · extract-rules · analyse · report
```

Both engine processes run the **same engine code** (`ai-engine/`, commit `df668dd`). The web app's project workflow
(Setup → Inputs → Planning rules → Readiness → Scenarios → Run analysis → Results → Compare → Report → Dashboard) uses
the workflow API through the backend's bridge; the contract 2.0 service is the backend's production integration and is
reachable from each project as **Engine (contract 2.0)**. The hybrid AI is inside the workflow: the on-device permit
reader on **Planning rules**, the hybrid explainer on **Results**.

- `frontend/`: React 19 + Vite. New in this edition: `src/firebase.js`, `src/ai/`, `src/engine/`.
- `backend/`: ASP.NET Core 10, EF Core, SQL Server. New in this edition: the engine workspace (`EngineWorkspaceController`,
  `Infrastructure/Analysis/EngineWorkspace*`), see [docs/ENGINE_WORKSPACE_API.md](docs/ENGINE_WORKSPACE_API.md).
- `ai-engine/`: the URBANOVA engine service (contract 2.0). See `ai-engine/docs/INTEGRATION_CONTRACT.md`.

## Verified

- **Case study NC-01 through the whole stack** (`scripts/e2e_fullstack.py`): 23 of 23 checks. The DXF is read
  (82 shapes, 17 buildings); the permit's rules are found; the analysis takes 171 s with live data; green space is
  11.1 % for the baseline and 17.6 % for the alternative; the baseline fails height, floors and green space and the
  alternative passes; the English report's SHA-256 matches.
- **Frontend error paths** (tested in the browser): no on-device model with *Confidential* on (refused, nothing sent);
  Firebase not configured; Firebase errors; a broken PDF; missing demo data. The answer checks (accept, retry, refuse;
  quote and value checks) were tested with fixed model answers.
- Backend unit tests: 1,871 passed.

## Limits (honest)

- **Results are indicative** and thresholds marked provisional stay provisional. NC-01 is a real vacant plot in New Cairo
  with an **invented** design, permit letter and prices. There is no pilot customer yet.
- **On-device AI needs Chrome 139+ on desktop** with Gemini Nano. Elsewhere the cloud fallback is used, except for
  documents marked confidential, which are then refused with a clear message.
- Gemini Nano has a small context: the permit reader reads the first 12 pages on the device; the engine reads longer and
  scanned documents (OCR) server-side.
- The online demo has no backend: it shows the full workspace on a **recorded** run of NC-01 (recorded from the real
  engine through the real backend with `scripts/record_demo.py`). Planning rules can be added and verified there, and the
  hybrid AI runs live; steps that run the engine need the full stack locally.
- **The backend bridge** to the engine's workflow API was quarantined upstream (the team's PR-1A) pending a security
  review. This edition turns it on **locally only**, with its own generated credential; each user gets a separate
  engine account. The production path is the contract 2.0 service.
- **Trend Detective** (long-term climate and satellite trends) is not part of engine `df668dd`, so it is hidden here.

## Hosting

- **Web app:** Firebase Hosting (with App Check reCAPTCHA Enterprise and Firebase AI Logic).
- **Backend and engine:** one AWS EC2 server (Docker Compose: Caddy HTTPS → .NET API → SQL Server Express + the
  engine's workflow API), see [deploy/aws/deploy.md](deploy/aws/deploy.md). All secrets are generated on the server.
- **Sign-in online is with Google** (no mail server for email codes). At most two analyses run at once; others wait.

## License

Apache-2.0 ([LICENSE](LICENSE)) for the engine and the code written for this edition; the platform from the URBANOVA
backend repository keeps its MIT license ([LICENSE-MIT](LICENSE-MIT)). Data credits are in every analysis result and in
[NOTICE.md](NOTICE.md).
