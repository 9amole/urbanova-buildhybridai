// The engine workspace, through the .NET API (docs/ENGINE_WORKSPACE_API.md), or the saved NC-01 demo.
import { api } from '../api';

const base = id => `/api/projects/${encodeURIComponent(id)}/engine`;
const call = (path, options = {}) => api.request(path, { auth: true, ...options });
const LONG = 16 * 60 * 1000; // analyse may take up to the engine's 14-minute deadline

export function liveWorkspace(projectId) {
  const form = (fields) => { const f = new FormData(); Object.entries(fields).forEach(([k, v]) => v != null && v !== '' && f.append(k, v)); return f; };
  return {
    demo: false,
    load: () => call(base(projectId)),
    uploadPlan: (file, epsg, design = 'baseline') => call(`${base(projectId)}/plan`, { method: 'POST', body: form({ file, epsg, design }), timeoutMs: 180000 }),
    saveDesign: (designId, features) => call(`${base(projectId)}/designs/${designId}`, { method: 'PUT', body: { features } }),
    removeAlternative: () => call(`${base(projectId)}/designs/alternative`, { method: 'DELETE' }),
    extractRules: file => call(`${base(projectId)}/rules/extract`, { method: 'POST', body: form({ file }), timeoutMs: 180000 }),
    saveRules: rules => call(`${base(projectId)}/rules`, { method: 'PUT', body: { rules } }),
    analyse: objectives => call(`${base(projectId)}/analyse`, { method: 'POST', body: objectives ? { objectives } : {}, timeoutMs: LONG }),
    report: lang => call(`${base(projectId)}/report`, { method: 'POST', body: { lang }, timeoutMs: 180000 }),
    reportFile: lang => call(`${base(projectId)}/report/${lang}`, { raw: true, timeoutMs: 120000 }),
  };
}

// Demo: case study NC-01 (a real vacant plot in New Cairo with a fictitious design and permit), with the engine's
// saved result. Edits stay in this browser tab; nothing is sent to a server except the AI calls you start.
async function demoJson(path) {
  let res;
  try { res = await fetch(path); } catch { throw new Error(`Could not load the demo data (${path}). Check your connection and reload.`); }
  // Static hosts often answer a missing file with the app's index.html (200, text/html), so check the type too.
  if (!res.ok || !(res.headers.get('content-type') || '').includes('json')) {
    throw new Error(`The demo data is missing (${path}: HTTP ${res.status}).`);
  }
  try { return await res.json(); } catch { throw new Error(`The demo data is damaged (${path}).`); }
}

export function demoWorkspace() {
  let state = null;
  const ensure = async () => {
    if (state) return state;
    const s = await demoJson('./demo/nc01_state.json');
    // Rules start empty: the visitor reads the permit with the hybrid AI. The engine's verified rules are kept
    // as `engineRules` for the "use the engine's rules instead" button.
    state = { projectId: 'demo-nc01', engineReady: false, demo: true, ...s, engineRules: s.rules, rules: [], rulesExtraction: null, lastRun: null, reports: {} };
    return state;
  };
  const unavailable = () => Promise.reject(new Error('Not available in the online demo: this step runs on the engine (run the full stack locally, see RUN_LOCALLY.md).'));
  return {
    demo: true,
    load: ensure,
    uploadPlan: unavailable,
    saveDesign: async (designId, features) => { const s = await ensure(); s.designs = s.designs.map(d => d.id === designId ? { ...d, features } : d); return { ...s }; },
    removeAlternative: unavailable,
    extractRules: unavailable,
    saveRules: async rules => { const s = await ensure(); s.rules = rules; return { ...s }; },
    analyse: async () => {
      const s = await ensure();
      const response = await demoJson('./demo/nc01_analyse_response.json');
      s.lastRun = { at: response.result?.generated_at, status: response.result?.status, durationMs: null, saved: true, response };
      return { ...s };
    },
    report: unavailable,
    reportFile: unavailable,
  };
}
