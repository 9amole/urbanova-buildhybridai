# Devpost submission text: URBANOVA (#BuildHybridAI 2026)

Copy each section into the Devpost form. Platform: **Web (Chrome)**.

## Tagline
Hybrid AI that reads confidential permit letters on the planner's own device and explains urban-heat results without making numbers up.

## Inspiration
Architects and planners in Egypt design for a climate where 40 days a year pass 35 °C. Every project also has a permit
letter: maximum height, floors, coverage, setbacks, green space. Those letters and the drawings are unpublished client
documents, so sending them to a cloud AI is usually not allowed. We wanted AI help that respects that.

## What it does
URBANOVA checks a design early, with every number traced to a source:
1. **Reads the CAD drawing** (DXF) and classifies every shape.
2. **Reads the permit letter on the device.** pdf.js extracts the text in the browser; Gemini Nano, through Firebase AI
   Logic, returns the planning conditions as structured JSON. With *Confidential* on, the request is `ONLY_ON_DEVICE`:
   the letter never leaves the browser. Each rule must quote the document word for word; quotes that are not on the
   cited page are dropped, and the planner verifies every rule.
3. **Analyses the design** with real satellite and climate data: surface temperature, shade hours, hotspots, green and
   hard surfaces, and checks the verified rules (URBANOVA engine).
4. **Explains the result** to the design team and answers questions, on the device when it can and with Gemini in the
   cloud when it can't. Answers may only use numbers from the analysis; otherwise they are retried once, then refused.
   Every answer is labelled "On device · private" or "Cloud · Gemini".
5. **Builds the report** in English and Arabic.

## How we built it
- **Firebase AI Logic hybrid inference** (Web SDK): `getGenerativeModel` with `InferenceMode.ONLY_ON_DEVICE` for
  confidential documents and `PREFER_ON_DEVICE` otherwise; `initializeDeviceModel` on the user's click with download
  progress; structured output on both paths (`responseConstraint` on the device, `responseJsonSchema` in the cloud);
  `inferenceSource` shown on every answer.
- **Firebase App Check** (reCAPTCHA Enterprise; debug provider in development) and **Remote Config** (cloud model,
  privacy default, routing threshold).
- A small **evidence pack** (about 6.6k characters for our case study) so the on-device model gets the facts that matter.
- The team's **.NET 10 API and SQL Server** keep the project; we finished its link to the URBANOVA engine
  (contract 2.0): plan, rules, analysis and verified report files.
- The **URBANOVA engine** (Python) does the science.

## Existing work and what we built during the submission period
URBANOVA existed before the contest: the engine and the team's backend and web app. **During the submission period we
built:** all of the Firebase AI Logic integration (hybrid inference, App Check, Remote Config), the on-device permit
reader with quote and value checks, the grounded results explainer, the new project workspace and the online demo, and
the backend's missing link to the engine (state in SQL Server, engine client, error mapping and retries, report checks).
Details file by file: `NOTICE.md` in the repository. URBANOVA has no public users yet.

## Challenges we ran into
- **A small model can make things up.** We made it quote the document and check the quote against the page, and we
  check every number in an explanation against the analysis.
- **A small context.** We rank and trim the evidence so the on-device model sees what matters and is told what was left out.
- **Privacy has to hold even when routing goes wrong.** Confidential answers that did not run on the device are discarded.

## Accomplishments that we're proud of
- The permit letter of our case study is read into rules without leaving the browser.
- The whole stack passes our end-to-end check on a realistic project (17 buildings, 9.6 ha): 23 of 23 checks, analysis in
  171 s with live data, the expected planning failures found, the report verified by SHA-256.

## What we learned
On-device and cloud models are one API with Firebase AI Logic, so the real design work is deciding **which task may go
where** and making that visible to the user.

## What's next
Pilot projects with planners in Egypt; Arabic permit letters on the device; Android with Gemini Nano.

## Built with
Firebase AI Logic, Gemini Nano, Gemini, Firebase App Check, Firebase Remote Config, Firebase Hosting, Chrome Prompt API,
React, Vite, pdf.js, ASP.NET Core, SQL Server, Python, FastAPI, Sentinel-2, Landsat, ERA5, OpenStreetMap.

---

# Video script (under 3 minutes, English)

Record in Chrome with Gemini Nano enabled. Keep the "Firebase AI Logic · hybrid" status panel visible.

| Time | Screen | Say |
|---|---|---|
| 0:00–0:20 | Landing page, then the NC-01 site | "Architects in Egypt design for 40 days a year above 35 °C, and every project has a permit letter. Those letters are confidential, so cloud AI is usually off the table." |
| 0:20–0:35 | Planning rules step; point at the status panel ("Gemini Nano ready") | "URBANOVA uses Firebase AI Logic hybrid inference: on the device when it can, in the cloud when it must." |
| 0:35–1:05 | *Confidential* on; choose `nc01_planning_conditions.pdf`; rules appear with the green "On device · private" badge | "With Confidential on, pdf.js reads the letter in the browser and Gemini Nano turns it into rules. Nothing is uploaded. Every rule quotes the letter; we check the quote is really there." |
| 1:05–1:20 | Verify two rules | "The planner verifies each rule before it is used." |
| 1:20–1:45 | Plan step (82 shapes from the DXF), then Analyse | "The engine reads the CAD drawing and analyses the design with real satellite and climate data." |
| 1:45–2:25 | Results: comparison table; "Summarise for the design team"; ask "Which permit conditions does the baseline fail?" | "The explanation runs on the device. It may only use numbers from the analysis; if it invents one, it is retried, then refused. The baseline fails height, floors and green space; the alternative fixes them." |
| 2:25–2:45 | Untick *Keep it on this device*, ask again in a browser without Gemini Nano (or show the cloud badge) | "On a machine without an on-device model, the same feature falls back to Gemini in the cloud, labelled, unless the document is confidential." |
| 2:45–3:00 | Report PDF, then the repo README | "Built with Firebase AI Logic, App Check and Remote Config. Confidential documents never leave the planner's device." |
