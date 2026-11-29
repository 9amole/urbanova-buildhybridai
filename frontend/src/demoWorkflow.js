// Online demo of the FULL project workflow without a backend: the workspace pages read a recorded run of case
// study NC-01 (recorded from the real engine through the real backend with scripts/record_demo.py).
// Planning rules can be added and verified in this tab (in memory). Everything else that would change data says so.

export const DEMO_PROJECT_ID = 'demo';
let enabled = false;
export const isDemo = () => enabled;
export function enableDemo(on = true) { enabled = on; }

const BASE = './demo/workflow/';
let manifestPromise = null;
const cache = new Map();
const extraRules = [];          // candidates added in the demo (for example by the on-device permit reader)
const decisions = new Map();    // rule id -> { status, value }

export class DemoError extends Error {}
const unavailable = () => new DemoError('Not available in the online demo: this step runs the engine. Run the full stack locally to do it (RUN_LOCALLY.md).');

function manifest() {
  if (!manifestPromise) {
    manifestPromise = fetch(`${BASE}manifest.json`).then(r => {
      if (!r.ok || !(r.headers.get('content-type') || '').includes('json')) throw new Error('The demo recording is missing.');
      return r.json();
    }).catch(e => { manifestPromise = null; throw e; });
  }
  return manifestPromise;
}

async function load(key, raw) {
  const m = await manifest();
  const entry = m.routes[key];
  if (!entry) throw unavailable();
  if (!cache.has(key)) {
    cache.set(key, fetch(BASE + entry.file).then(async r => {
      if (!r.ok) throw new Error(`The demo recording is incomplete (${key}).`);
      return entry.type.includes('json') ? { json: await r.json() } : { blob: await r.blob() };
    }).catch(e => { cache.delete(key); throw e; }));
  }
  const got = await cache.get(key);
  if (raw) return got.blob || new Blob([JSON.stringify(got.json)], { type: 'application/json' });
  return got.json === undefined ? got.blob : structuredClone(got.json);
}

/** The .NET project record of the demo project. */
export async function demoProject() {
  const r = await fetch(`${BASE}dotnet_project.json`);
  if (!r.ok) throw new Error('The demo recording is missing.');
  return r.json();
}

function applyRuleChanges(payload) {
  const rules = [...payload.rules, ...extraRules].map(r => decisions.has(r.id) ? { ...r, ...decisions.get(r.id) } : r);
  return { ...payload, rules };
}

/** Same contract as api.workflow(path, options): resolves { status, payload }. */
export async function demoWorkflow(path, options = {}) {
  const method = (options.method || 'GET').toUpperCase();
  const pid = (await manifest()).pid;
  if (method === 'GET') {
    let payload = await load(`GET ${path}`, options.raw);
    if (path === `/projects/${pid}/rules`) payload = applyRuleChanges(payload);
    return { status: 200, payload };
  }
  const body = options.body || {};
  if (method === 'POST' && path === `/projects/${pid}/readiness-check`) {
    return { status: 200, payload: await load(`POST ${path}#${body.scenario_id || ''}`) };
  }
  if (method === 'POST' && path === `/projects/${pid}/rules`) {
    const rule = { id: `rul_demo_${extraRules.length + 1}`, project_id: pid, rule_type: body.rule_type, value: Number(body.value),
      unit: null, exact_text: body.exact_text || null, page: body.page ?? null, document_name: body.source, origin: 'manual_entry',
      confidence: 'user_entered', status: 'candidate', notes: 'Added in the online demo (kept in this browser tab only).' };
    extraRules.push(rule);
    return { status: 201, payload: rule };
  }
  const decision = /^\/rules\/([\w-]+)\/decision$/.exec(path);
  if (method === 'POST' && decision) {
    decisions.set(decision[1], { status: body.decision, ...(body.value != null ? { value: body.value } : {}) });
    return { status: 200, payload: { id: decision[1], status: body.decision } };
  }
  throw unavailable();
}
