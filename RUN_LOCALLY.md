# Run URBANOVA locally (Windows)

Four processes: the engine's workflow API (Python, port 8000), the engine service (contract 2.0, port 8080), the API (.NET, port 5202) and the web app (Vite, port 5173). Both engine processes run the same code in `ai-engine/`.
`scripts/run-local.ps1` starts all four and creates the local keys (service key, bridge key, JWT key, OTP key) once in
`.local/secrets.json`, which git ignores. The keys are never printed.

## 1. Install once

| Tool | Version | Check |
|---|---|---|
| Python | 3.11 | `python --version` |
| Tesseract OCR with Arabic and English (for scanned PDFs) | 5.x | `tesseract --list-langs` |
| .NET SDK | 10.0 | `dotnet --list-sdks` |
| SQL Server LocalDB | 2019+ | `sqllocaldb info` |
| EF Core tools | 10.x | `dotnet tool install --global dotnet-ef` |
| Node.js | 20+ | `node --version` |
| Chrome (for on-device AI) | 139+ desktop | `chrome://settings/help` |

```powershell
cd ai-engine
python -m venv .venv
.\.venv\Scripts\python -m pip install -r requirements.txt
# The engine's shape model is not in git (trained from OpenStreetMap, ODbL). Build it once (needs internet, a few minutes):
.\.venv\Scripts\python scripts\train_feature_classifier.py fetch
.\.venv\Scripts\python scripts\train_feature_classifier.py train
cd ..\frontend
npm ci
```

`backend/global.json` pins SDK 10.0.402. With an older 10.0 SDK, run `dotnet` from a folder outside `backend/`
(the run script does this).

## 2. Firebase (for the AI)

1. Create a Firebase project; in **AI Services → AI Logic** click **Get started** and choose **Gemini Developer API**.
2. Register a **web app**; copy its config into `frontend/.env.local` (template: `frontend/.env.example`).
3. **App Check:** register the web app with **reCAPTCHA Enterprise** and put the site key in `VITE_RECAPTCHA_ENTERPRISE_KEY`.
   For `npm run dev`, the debug provider is used: open the app, copy the `AppCheck debug token` from the browser console
   and add it under **App Check → Apps → ⋮ → Manage debug tokens**. Never commit it.
4. **On-device model:** in Chrome set `chrome://flags/#prompt-api-for-gemini-nano-multimodal-input` to **Enabled** and
   relaunch. The model downloads on first use (several minutes).

Without Firebase the app still runs; the AI panels say that Firebase is not configured.

## 3. Start

```powershell
powershell -ExecutionPolicy Bypass -File scripts\run-local.ps1
```

It starts the engine service (live mode, local file store in `.local/engine-data`) and the workflow API (data in
`.local/workflow-data`), migrates the database `Urbanova_Hybrid` on LocalDB, starts the API with the workflow bridge on
(local only) and the web app. Logs are in `.local/`. Parts can be started alone with `-Only engine|workflow|api|web`.

Then open `http://localhost:5173`:
- **Online demo, no account:** `http://localhost:5173/#/demo/rules`.
- **Full workflow:** create an account (in development the verification email is written to
  `backend/src/Urbanova.Api/AppData/mail/`), create a project at latitude 29.99681, longitude 31.4825 with the boundary
  `nc01_site_boundary.geojson`, and follow `ai-engine/case_studies/new_cairo_nc01/CASE_STUDY.md` §3 step by step
  (Setup, Inputs, Planning rules, Readiness, Scenarios, Run analysis, Results, Compare, Report, Dashboard).
  On **Planning rules**, try the on-device permit reader; on **Results**, the hybrid explainer.

## 4. Check it

```powershell
ai-engine\.venv\Scripts\python scripts\e2e_workflow.py
ai-engine\.venv\Scripts\python scripts\e2e_fullstack.py
```

`e2e_workflow.py` plays the full project workflow through the backend bridge; `e2e_fullstack.py` plays the contract 2.0
engine workspace (23 checks). Both use case study NC-01 with live data and print one line per check.

## Notes

- The engine listens on all interfaces (port 8080) and requires the service key on every route except health. Use it
  on a trusted network, or block the port in the firewall.
- To stop everything, close the processes `python` (urbanova.service), `dotnet` (Urbanova.Api) and `node` (vite).
