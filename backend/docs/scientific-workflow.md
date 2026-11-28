# Native project dashboard and scientific workflow

The React dashboard lists projects from the .NET `/api/projects` API and SQL Server.
Creating a project saves a draft immediately, with no request to the AI service. Opening
it takes the user to native React Project Setup: project details, coordinates, a real
basemap and pin, boundary drawing/import/pasting, objectives and the synthetic-data flag.

Save draft persists these fields in SQL. Save & connect site provisions or updates a
scientific project through the deployed AI service's existing API. Save & confirm location
also confirms the saved site. Analyses stay gated by the scientific service's confirmation
and readiness checks. The AI project source and deployment are unchanged.

## Storage and identifiers

- `Projects` and `Sites` remain the catalog of record in SQL Server.
- `Projects.ScientificProjectId` stores the durable remote identifier; SQL project IDs
  stay in browser routes. `Projects.SyntheticData` preserves the test-data setting.
- Objectives are saved as a JSON array in the existing `AnalysisObjective` field.
- `POST /api/projects/{id}/scientific/sync` checks ownership, provisions the engine
  account server-side, and saves the remote link. An interrupted link save is recovered
  using the backend-project marker in the remote description. Unchanged coordinates and
  boundaries are omitted from updates so the service does not reset confirmation.
- AI outages leave SQL projects available. Connecting can be retried. Existing SQL-only
  projects are shown without invented results; they can complete setup later.
- Scientific uploads, rules, rates, scenarios, jobs, observations, results and reports
  remain persisted by the deployed scientific service and are read through the backend.
  Its storage must remain durable. Existing AI-only projects are not automatically
  imported into the SQL catalog.

The native project steps are Site, Inputs, Planning rules, Readiness, Scenarios, Run
analysis, Results, project Trend Detective, Compare, Report and project Dashboard.
Uploads use real multipart data, rules retain quotes/pages and explicit verification,
progress polls saved jobs, and result layers/downloads retain their original bytes.
Project cards show a thermal image only when a saved surface-heat raster exists; otherwise
they show the stored boundary/location and mark results unavailable.

Project and public/global Trend Detective pages now use native React views and the
existing scientific API. Saved Landsat and NASA POWER trend series, statistical verdicts,
regional maps and change layers are displayed directly. The earlier embedded UI adapter
remains available for compatibility but is no longer the dashboard's active interface.

The project dashboard reads both scientific modes: `tiles.site` for existing-land runs
and `tiles.metrics` for design runs. It also displays `existing.trends` and
`existing.site_trends`, even when a trend-only run contains no instantaneous surface-heat
or vegetation metrics. Missing metrics keep their source reason. Saved scenarios and
their unanalysed status are displayed without assigning them made-up results.

Readiness is checked on opening the page and its counts are derived from the returned
analysis entries. Run analysis defaults to the active baseline; superseded baselines are
excluded. The regional/plot Trend Detective has separate state, so visiting it cannot
replace the design run's module selection. Results, report and trend links carry the
selected run in the URL. Reports display the actual generated HTML in a sandboxed frame;
comparisons restore saved results and use the API's aggregate scores and cost subtotals.

The Results screen exposes objective coverage, optional AI-assisted text, saved insights,
map layers/legends, hotspot causes and measured options, findings and their explanations,
metrics, limitations and questions. AI text is enabled only by an explicit project setting
change; unavailable models and automatic summaries retain their original labels.

## Configuration and migration

- `AiEngine:BaseUrl`: the existing deployed AI origin.
- `AiEngine:BridgeKey`: stable private secret, at least 32 bytes. It derives a separate
  engine account per backend user. When omitted, `Jwt:Key` is used. Changing this key
  requires an account migration to retain access to existing scientific projects.
- `Cors:AllowedOrigins`: actual frontend origins, also used for the public detective frame.
- Frontend `VITE_API_URL`: .NET backend origin. Project pages never need an AI URL.

Apply the additive `AddScientificProjectLink` migration before starting the updated API:

```powershell
dotnet ef database update --project src/Urbanova.Infrastructure --startup-project src/Urbanova.Api
```

The migration has been applied to local `Urbanova_Dev` on `SQLEXPRESS`. Runtime environment
variables and command-line settings take precedence over `appsettings.Local.json`.
Deploy backend and frontend together; no AI redeployment is required.

## Verification

- Frontend production build and the browser message bridge tests.
- `ProjectScientificTests`: real SQL test database, stubbed engine HTTP only. Covers SQL
  draft persistence before science, durable/idempotent linking, unchanged location handling,
  retry recovery, provider outages and cross-user isolation.
- `WorkflowGatewayTests`: authentication, file bytes, binary downloads and error statuses.
- Headless browser acceptance: create a project through the UI, save sample coordinates and
  boundary, reload, verify the SQL values and dashboard card, and check desktop/mobile layout.
  The acceptance draft is deleted afterwards and does not create an AI project.

Synthetic sample inputs still need the synthetic/test-data flag. Observed data, modelled
design impacts, missing provider values and AI explanations retain their source labels.
Live scientific analyses are subject to the deployed service's inputs, availability and
stated limitations.
