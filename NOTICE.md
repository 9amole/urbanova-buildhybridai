# Notice: what existed before #BuildHybridAI, and what was built during it

The contest rules ask entrants to disclose pre-existing work and summarise what was built during the submission
period (Nov 11 – Nov 30, 2026). This repository combines three pieces.

## Pre-existing work (before Nov 11, 2026, or built outside this project)

| Folder | What it is | Origin | License |
|---|---|---|---|
| `ai-engine/` | URBANOVA's scientific engine (Python): satellite and climate data, shade, planning checks, interventions optimiser, reports in English and Arabic, and the stateless engine service (contract 2.0, stage S20) | The URBANOVA engine repository, commit `df668dd` (copied unchanged except for local run notes) | Apache-2.0 (this repository's `LICENSE`) |
| `backend/` | .NET 10 REST API: accounts, companies, projects, files, SQL Server, and the contract 2.0 mapper and typed client (E1–E4) for the engine | The URBANOVA backend repository (`AbdulrahmanTawhed/Urbanova`), commit `3e2e1af`, used with its authors' permission | MIT (`LICENSE-MIT`) |
| `frontend/` | React + Vite web app: landing page, sign-in, dashboard, settings | Same backend repository, commit `3e2e1af` | MIT (`LICENSE-MIT`) |

Parts of the engine work in `ai-engine/` (contract 2.0, the container, the end-to-end test) were done in November 2026
in the engine's own repository, partly before and partly during the submission period. They are disclosed here as
pre-existing because they were not built for this contest.

## Built during the submission period, for this entry

**Hybrid AI with Firebase AI Logic (frontend):**
- `frontend/src/firebase.js`: Firebase app, App Check (reCAPTCHA Enterprise; debug provider in development), AI Logic (Gemini Developer API), Remote Config (cloud model, privacy default, routing threshold).
- `frontend/src/ai/hybrid.js`: one wrapper for every AI call (`getGenerativeModel` with `InferenceMode`; `initializeDeviceModel` on a user gesture; the response's `inferenceSource` recorded and shown; confidential tasks run `ONLY_ON_DEVICE` and any non-device answer is discarded).
- `frontend/src/ai/permitReader.js`: the permit letter is read by pdf.js in the browser and turned into structured planning rules by Gemini Nano on the device (structured JSON output); a rule is kept only if its quote is on the cited page and its value is in the quote.
- `frontend/src/ai/explainer.js`, `frontend/src/ai/evidence.js`: explains the engine's result from a small evidence pack sized for the on-device model; answers whose numbers are not in the evidence are retried once with a short note, then refused.
- `frontend/src/engine/*`: the new project workspace on the engine (plan, planning rules, analyse, results and AI, report) and the public online demo (`#/demo`).

**The backend finished on contract 2.0 (it previously had no path from the app to the engine):**
- `backend/src/Urbanova.Infrastructure/Analysis/EngineWorkspace*.cs`, `EngineServiceClient.cs`, `EngineErrorMapping.cs`, `backend/src/Urbanova.Api/Controllers/EngineWorkspaceController.cs`, one EF migration (`EngineWorkspace`): project state in SQL Server; extract-plan, extract-rules, analyse (through the existing E3 mapper and client and the E4 normaliser) and report; engine error mapping and a bounded retry policy; report files checked by size and SHA-256.
- Contract: `docs/ENGINE_WORKSPACE_API.md`.

**The full project workflow restored:** the team's workspace pages run against the engine's workflow API through the backend bridge (turned on locally only in this edition); the hybrid AI is added to Planning rules and Results (`frontend/src/ai/ui.jsx`); Trend Detective is hidden because it is not in engine `df668dd`.

**Running and checking it:** `scripts/run-local.ps1` (whole stack, keys generated locally and never printed), `scripts/e2e_workflow.py` (the full workflow on NC-01 through the bridge), `scripts/record_demo.py` (records that run for the online demo, `frontend/src/demoWorkflow.js`), `scripts/e2e_fullstack.py` (NC-01 through the contract 2.0 engine workspace).

**Hosting:** `deploy/aws/` (Docker Compose, Caddy, engine image, database migration, bootstrap) for one AWS EC2 server; the web app on Firebase Hosting; Google sign-in for the hosted site.

## Third-party data and services

Satellite and climate data used by the engine are credited in every result (`datasets[].attribution`), for example
Open-Meteo (CC BY 4.0, Copernicus ERA5), OpenStreetMap contributors (ODbL), ESA WorldCover and Copernicus Sentinel.
Case study NC-01 is a real vacant plot in New Cairo with an invented design, permit letter and prices (test currency XTS).
