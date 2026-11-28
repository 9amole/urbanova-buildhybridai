// The project workspace on the S20 engine (contract 2.0) through the .NET API, with Firebase AI Logic
// hybrid inference for the two AI jobs: reading the permit PDF and explaining the result.
import { useEffect, useMemo, useState } from 'react';
import { liveWorkspace, demoWorkspace } from './client';
import { extractRules, RULE_TYPES } from '../ai/permitReader';
import { explain } from '../ai/explainer';
import { deviceModelState, onUsage, usage as initialUsage, sourceLabel } from '../ai/hybrid';
import { appCheckState, firebaseConfigured } from '../firebase';
import '../styles/workflow.css';
import '../styles/hybrid.css';

const STEPS = [['plan', '1 · Plan'], ['rules', '2 · Planning rules'], ['analyse', '3 · Analyse'], ['results', '4 · Results & AI'], ['report', '5 · Report']];
const num = (v, d = 2) => (typeof v === 'number' ? v.toLocaleString(undefined, { maximumFractionDigits: d }) : '—');
const msg = e => e?.detail || e?.message || 'Something went wrong.';

export default function EngineWorkspace({ projectId, projectName, demo = false, tab, hrefFor }) {
  const ws = useMemo(() => (demo ? demoWorkspace() : liveWorkspace(projectId)), [demo, projectId]);
  const [state, setState] = useState(null), [error, setError] = useState(''), [notice, setNotice] = useState(''), [busy, setBusy] = useState('');
  const step = STEPS.some(([id]) => id === tab) ? tab : 'plan';
  useEffect(() => { let alive = true; ws.load().then(s => alive && setState(s)).catch(e => alive && setError(msg(e))); return () => { alive = false; }; }, [ws]);
  const act = async (label, fn, done) => {
    setBusy(label); setError(''); setNotice('');
    try { const s = await fn(); if (s && s.designs) setState(s); if (done) setNotice(typeof done === 'function' ? done(s) : done); return s; }
    catch (e) { setError(msg(e)); return undefined; }
    finally { setBusy(''); }
  };
  if (!state) return <div className="wf">{error ? <p className="wf-message error" role="alert">{error}</p> : <p role="status">Loading the project…</p>}</div>;
  const shared = { ws, state, setState, act, busy, demo };
  return <div className="wf">
    <header className="wf-page-head"><div>
      <a className="wf-back" href={demo ? '#/' : '#/dashboard'}>{demo ? 'URBANOVA / Online demo' : `Projects / ${projectName || ''}`}</a>
      <h1>{STEPS.find(([id]) => id === step)[1].replace(/^\d · /, '')}</h1>
      <p>{demo ? 'Case study NC-01: a real vacant plot in New Cairo with a fictitious design and permit. Demo data.' : 'Engine contract 2.0 · results are indicative, thresholds provisional.'}</p>
    </div><HybridStatus /></header>
    {demo && <p className="wf-message">DEMO DATA · Case study NC-01, fictitious design and permit letter. The analysis shown was computed by the URBANOVA engine with live satellite and climate data; the AI runs here, in your browser.</p>}
    <nav className="wf-step-nav" aria-label="Project steps">{STEPS.map(([id, label]) => <a key={id} className={step === id ? 'active' : ''} href={hrefFor(id)}>{label}</a>)}</nav>
    {error && <p className="wf-message error" role="alert">{error}</p>}
    {notice && <p className="wf-message ok" role="status">{notice}</p>}
    {busy && <p className="wf-busy" role="status">{busy}</p>}
    {step === 'plan' ? <PlanStep {...shared} /> : step === 'rules' ? <RulesStep {...shared} /> : step === 'analyse' ? <AnalyseStep {...shared} next={hrefFor('results')} />
      : step === 'results' ? <ResultsStep {...shared} /> : <ReportStep {...shared} />}
  </div>;
}

// ---------- the hybrid AI status: where AI runs on this machine ----------
function HybridStatus() {
  const [device, setDevice] = useState('checking'), [counts, setCounts] = useState({ ...initialUsage });
  useEffect(() => { deviceModelState().then(setDevice); return onUsage(setCounts); }, []);
  const deviceText = { available: 'Gemini Nano ready', downloadable: 'Gemini Nano: downloads on first use', downloading: 'Gemini Nano downloading…',
    unavailable: 'No on-device model on this device', unsupported: 'Browser has no on-device AI (Chrome 139+ desktop)', checking: 'Checking on-device AI…' }[device] || device;
  return <aside className="hy-status" aria-label="AI status">
    <b>Firebase AI Logic · hybrid</b>
    <span className={device === 'available' ? 'ok' : device === 'unsupported' || device === 'unavailable' ? 'warn' : ''}>{deviceText}</span>
    <span>{firebaseConfigured ? `App Check: ${appCheckState}` : 'Firebase not configured'}</span>
    <span>Answers: {counts.on_device || 0} on device · {counts.in_cloud || 0} in cloud</span>
  </aside>;
}
export function SourceBadge({ source, ms }) {
  if (!source) return null;
  return <span className={`hy-source ${source === 'on_device' ? 'device' : 'cloud'}`}>{sourceLabel(source)}{ms != null ? ` · ${(ms / 1000).toFixed(1)} s` : ''}</span>;
}
function Progress({ value }) { return value == null ? null : <progress max="1" value={value} aria-label="On-device model download" />; }

// ---------- 1. Plan ----------
function PlanStep({ ws, state, act, busy, demo }) {
  const [design, setDesign] = useState('baseline');
  const upload = e => { e.preventDefault(); const f = new FormData(e.currentTarget); const file = f.get('file');
    if (!file?.size) return;
    act('Reading the drawing with the engine…', () => ws.uploadPlan(file, f.get('epsg'), design), s => `Plan read: ${s.designs.find(d => d.id === design)?.features?.features?.length || 0} features.`); };
  return <>
    <section className="wf-panel"><h2>Upload the design</h2>
      <p className="wf-muted">A DXF from CAD (give its EPSG code; NC-01 uses 32636) or a GeoJSON. The engine reads, places and classifies every shape; you then check heights and types.</p>
      {demo ? <p className="wf-empty">The online demo already contains the NC-01 baseline (read from <a href="./demo/nc01_baseline_plan.dxf">nc01_baseline_plan.dxf</a>) and the alternative.</p>
        : <form onSubmit={upload}><div className="wf-grid-3">
          <label>Design<select value={design} onChange={e => setDesign(e.target.value)}><option value="baseline">Baseline</option><option value="alternative">Alternative</option></select></label>
          <label>File (DXF or GeoJSON)<input name="file" type="file" accept=".dxf,.geojson,.json" required /></label>
          <label>EPSG code (DXF)<input name="epsg" placeholder="32636" /></label></div>
          <button className="wf-primary" disabled={!!busy}>Read the drawing</button></form>}
    </section>
    {state.designs.map(d => <DesignPanel key={d.id} design={d} ws={ws} act={act} busy={busy} demo={demo} />)}
    {!state.designs.length && <p className="wf-empty">No design yet.</p>}
  </>;
}
function DesignPanel({ design, ws, act, busy, demo }) {
  const [rows, setRows] = useState(() => design.features?.features || []);
  useEffect(() => setRows(design.features?.features || []), [design]);
  const buildings = rows.map((f, i) => [f, i]).filter(([f]) => f.properties?.feature_type === 'building');
  const set = (i, k, v) => setRows(r => r.map((f, j) => j === i ? { ...f, properties: { ...f.properties, [k]: v === '' ? null : Number(v) } } : f));
  const missing = buildings.filter(([f]) => !(f.properties?.height_m > 0)).length;
  return <section className="wf-panel">
    <header><div><h2>{design.name || design.id} <span className="wf-badge">{design.kind}</span></h2>
      <p>{Object.entries(design.summary?.by_type || {}).map(([k, v]) => `${v} ${k.replaceAll('_', ' ')}`).join(' · ')}</p></div>
      {design.id === 'alternative' && !demo && <button disabled={!!busy} onClick={() => act('Removing…', () => ws.removeAlternative(), 'Alternative removed.')}>Remove</button>}</header>
    {(design.warnings || []).map((w, i) => <p key={i} className="wf-message">{typeof w === 'string' ? w : w.message}</p>)}
    {missing > 0 && <p className="wf-message">{missing} building(s) have no height. Heights are not in most DXF files; enter them so shade and height checks can run.</p>}
    <details open={missing > 0}><summary>Buildings ({buildings.length}): height and floors</summary>
      <div className="wf-table-wrap"><table><thead><tr><th>Building</th><th>Height (m)</th><th>Floors</th></tr></thead><tbody>
        {buildings.map(([f, i]) => <tr key={i}><td>{f.properties?.name || f.properties?.layer || `Building ${i + 1}`}</td>
          <td><input type="number" min="0" step="0.1" value={f.properties?.height_m ?? ''} onChange={e => set(i, 'height_m', e.target.value)} /></td>
          <td><input type="number" min="0" step="1" value={f.properties?.floors ?? ''} onChange={e => set(i, 'floors', e.target.value)} /></td></tr>)}
      </tbody></table></div>
      <button className="wf-primary" disabled={!!busy} onClick={() => act('Saving the reviewed design…', () => ws.saveDesign(design.id, { type: 'FeatureCollection', features: rows }), 'Design saved.')}>Save reviewed design</button>
    </details>
  </section>;
}

// ---------- 2. Planning rules: the on-device permit reader + the engine ----------
function RulesStep({ ws, state, act, busy, demo }) {
  const [confidential, setConfidential] = useState(true), [progress, setProgress] = useState(null), [stage, setStage] = useState('');
  const [aiResult, setAiResult] = useState(null), [aiError, setAiError] = useState('');
  const rules = state.rules || [];
  const save = (next, done) => act('Saving rules…', () => ws.saveRules(next), done);
  const readOnDevice = async file => {
    setAiError(''); setAiResult(null); setProgress(null);
    try {
      const out = await extractRules(file, { confidential, onProgress: p => setProgress(p < 1 ? p : null), onStage: setStage });
      setAiResult(out);
      const existing = new Set(rules.map(r => `${r.ruleType}|${r.value}`));
      const added = out.rules.filter(r => !existing.has(`${r.rule_type}|${r.value}`)).map((r, i) => ({
        id: `ai-${Date.now()}-${i}`, ruleType: r.rule_type, value: r.value, unit: RULE_TYPES[r.rule_type]?.unit, page: r.page,
        exactText: r.exact_text, document: out.document, origin: out.source, confidence: 'model', notes: [], status: 'candidate' }));
      if (added.length) await save([...rules, ...added], `${added.length} candidate rule(s) added. Verify each against the quoted wording.`);
    } catch (e) { setAiError(msg(e)); }
    finally { setStage(''); setProgress(null); }
  };
  const decide = (id, status, value) => save(rules.map(r => r.id === id ? { ...r, status, value: value ?? r.value } : r), status === 'verified' ? 'Rule verified.' : 'Rule rejected.');
  return <>
    <section className="wf-panel hy-feature">
      <header><div><h2>Read the permit letter on this device</h2>
        <p>Firebase AI Logic hybrid inference. With <b>Confidential</b> on, the PDF is read by pdf.js in your browser and the conditions are found by Gemini Nano on this device: the document never leaves it. With it off, the app falls back to Gemini in the cloud when the device has no model.</p></div></header>
      <label className="wf-check"><input type="checkbox" checked={confidential} onChange={e => setConfidential(e.target.checked)} /> Confidential document: on-device only</label>
      <label>Planning PDF<input type="file" accept="application/pdf" disabled={!!busy || !!stage} onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) readOnDevice(f); }} /></label>
      {demo && <p className="wf-muted">Try it with the fictitious NC-01 permit: <a href="./demo/nc01_planning_conditions.pdf" download>download nc01_planning_conditions.pdf</a>, then choose it above.
        {state.engineRules?.length > 0 && <> Or <button type="button" disabled={!!busy} onClick={() => save(state.engineRules, 'Loaded the conditions the engine extracted and a planner verified.')}>use the engine's verified rules</button></>}</p>}
      {stage && <p className="wf-busy" role="status">{stage}</p>}<Progress value={progress} />
      {aiError && <p className="wf-message error" role="alert">{aiError}</p>}
      {aiResult && <div className="hy-result"><SourceBadge source={aiResult.source} ms={aiResult.ms} />
        <span> {aiResult.rules.length} condition(s) found with their exact wording{aiResult.dropped.length ? `; ${aiResult.dropped.length} answer(s) dropped because the quote or value was not in the document` : ''}.</span>
        {aiResult.truncated && <p className="wf-message">Only the first pages were read on the device. Use the engine for the rest.</p>}</div>}
    </section>
    {!demo && <section className="wf-panel"><h2>Or let the engine read it</h2><p className="wf-muted">Server-side, with OCR for scanned PDFs. Use this for documents that are not confidential.</p>
      <input type="file" accept="application/pdf" disabled={!!busy} onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) act('The engine is reading the document…', () => ws.extractRules(f), s => `Engine found ${s.rules.filter(r => r.origin === 'engine').length} candidate(s).`); }} />
      {state.rulesExtraction?.pagesNotRead?.length > 0 && <p className="wf-message">Pages not read: {state.rulesExtraction.pagesNotRead.join(', ')}. "Not read" is not "no conditions".</p>}
    </section>}
    <section className="wf-panel"><h2>Conditions ({rules.filter(r => r.status === 'verified').length} verified of {rules.length})</h2>
      <p className="wf-muted">Only verified rules are checked by the analysis. Check each value against the quoted wording.</p>
      <div className="wf-table-wrap"><table><thead><tr><th>Condition</th><th>Value</th><th>Source wording</th><th>Found by</th><th>Status</th><th></th></tr></thead><tbody>
        {rules.map(r => <RuleRow key={r.id} rule={r} busy={busy} decide={decide} />)}</tbody></table></div>
      {!rules.length && <p className="wf-empty">No conditions yet. Read the permit letter above.</p>}
    </section>
  </>;
}
function RuleRow({ rule: r, busy, decide }) {
  const [value, setValue] = useState(r.value ?? '');
  const origin = r.origin === 'on_device' ? <span className="hy-source device">On device</span> : r.origin === 'in_cloud' ? <span className="hy-source cloud">Cloud AI</span> : r.origin;
  return <tr><td>{RULE_TYPES[r.ruleType]?.label || r.ruleType}</td>
    <td><input type="number" step="any" value={value} onChange={e => setValue(e.target.value)} aria-label="Value" /> {r.unit || RULE_TYPES[r.ruleType]?.unit}</td>
    <td><q>{r.exactText}</q><small className="wf-cell-note">{r.document}{r.page ? ` · p. ${r.page}` : ''}</small></td>
    <td>{origin}</td><td><span className={`wf-badge ${r.status === 'verified' ? 'ok' : r.status === 'rejected' ? 'bad' : ''}`}>{r.status}</span></td>
    <td><button disabled={!!busy || value === '' || !Number.isFinite(Number(value))} onClick={() => decide(r.id, 'verified', Number(value))}>Verify</button>
      <button disabled={!!busy} onClick={() => decide(r.id, 'rejected')}>Reject</button></td></tr>;
}

// ---------- 3. Analyse ----------
const OBJECTIVES = [['main_concerns', 'Main concerns'], ['surface_heat', 'Surface heat'], ['shade', 'Shade'], ['planning_compliance', 'Planning compliance'], ['compare_alternatives', 'Compare alternatives']];
function AnalyseStep({ ws, state, act, busy, demo, next }) {
  const [objectives, setObjectives] = useState(OBJECTIVES.map(([k]) => k));
  const verified = (state.rules || []).filter(r => r.status === 'verified').length;
  const hasAlt = state.designs.some(d => d.id === 'alternative');
  const run = () => act(demo ? 'Loading the saved engine result…' : 'The engine is analysing: live satellite and climate data, shade, planning checks and options. This takes about 2 minutes for NC-01…',
    () => ws.analyse(objectives), s => `Analysis ${s.lastRun?.status?.replaceAll('_', ' ') || 'done'}${s.lastRun?.durationMs ? ` in ${Math.round(s.lastRun.durationMs / 1000)} s` : ''}.`);
  return <section className="wf-panel"><h2>Run the analysis</h2>
    <div className="wf-mini-stats"><div><small>Designs</small><b>{state.designs.length} {hasAlt ? '(baseline + alternative)' : ''}</b></div><div><small>Verified rules</small><b>{verified}</b></div><div><small>Engine</small><b>{demo ? 'saved result' : state.engineReady ? 'ready' : 'not ready'}</b></div></div>
    <fieldset><legend>Objectives</legend><div className="wf-chips">{OBJECTIVES.map(([k, l]) => <label key={k} className={objectives.includes(k) ? 'selected' : ''}><input type="checkbox" checked={objectives.includes(k)} onChange={e => setObjectives(o => e.target.checked ? [...o, k] : o.filter(x => x !== k))} />{l}</label>)}</div></fieldset>
    {!demo && !state.engineReady && <p className="wf-message">The engine is not ready. Start it (RUN_LOCALLY.md) and reload.</p>}
    <div className="wf-actions"><button className="wf-primary" disabled={!!busy || !state.designs.length || !objectives.length} onClick={run}>{demo ? 'Show the engine result' : 'Run analysis'}</button>
      {state.lastRun && <a className="wf-button" href={next}>Open results →</a>}</div>
    {state.lastRun && <p className="wf-muted">Last run: {state.lastRun.at ? new Date(state.lastRun.at).toLocaleString() : ''} · {state.lastRun.status}</p>}
  </section>;
}

// ---------- 4. Results + hybrid explainer ----------
const SHOWN = [['green_space_pct', 'Green space'], ['hard_surface_pct', 'Hard surface'], ['building_coverage_ratio_pct', 'Building coverage'], ['max_building_height_m', 'Tallest building'], ['max_building_floors', 'Most floors'], ['lst_site_median_c', 'Surface temperature (median)'], ['climate_hot_season_mean_tmax_c', 'Hot-season max air temp.'], ['climate_mean_annual_TX35_days', 'Days ≥ 35 °C / year']];
function ResultsStep({ state }) {
  const res = state.lastRun?.response?.result;
  if (!res) return <p className="wf-empty">No analysis yet. Run it on the Analyse step.</p>;
  const metric = (d, k) => d.metrics?.find(m => m.metric_name === k);
  return <>
    <Explainer response={state.lastRun.response} />
    <section className="wf-panel"><h2>Design comparison</h2>
      <div className="wf-table-wrap"><table><thead><tr><th>Indicator</th>{res.designs.map(d => <th key={d.design_id}>{d.design_name || d.design_id}</th>)}</tr></thead><tbody>
        {SHOWN.map(([k, l]) => <tr key={k}><td>{l}</td>{res.designs.map(d => { const m = metric(d, k); return <td key={d.design_id}>{m?.state === 'available' ? `${num(m.value)} ${m.unit || ''}` : 'not available'}</td>; })}</tr>)}
        <tr><td>Hotspots (high)</td>{res.designs.map(d => <td key={d.design_id}>{d.hotspots?.length || 0} ({d.hotspots?.filter(h => h.severity === 'high').length || 0})</td>)}</tr>
      </tbody></table></div></section>
    {res.designs.map(d => <section className="wf-panel" key={d.design_id}><header><div><h2>{d.design_name || d.design_id}</h2><p>{d.status?.replaceAll('_', ' ')}</p></div></header>
      {(d.findings || []).filter(f => f.category === 'planning').map(f => <p key={f.id} className="wf-message error">{f.title}</p>)}
      {!(d.findings || []).some(f => f.category === 'planning') && <p className="wf-message ok">No verified planning condition fails.</p>}
      {Object.entries(d.modules || {}).filter(([, m]) => m.status !== 'completed').map(([k, m]) => <p key={k} className="wf-message">{m.label || k}: {m.status}{m.reason ? `: ${m.reason}` : ''}</p>)}
      <details><summary>Top recommendations ({d.recommendations?.length || 0})</summary><ul className="wf-claim-list">{(d.recommendations || []).slice(0, 6).map(r => <li key={r.id}><b>{r.title}</b>: {r.problem}</li>)}</ul></details>
    </section>)}
    <section className="wf-panel"><h2>Data sources</h2><ul className="wf-record-list">{[...new Set((res.datasets || []).map(d => d.attribution).filter(Boolean))].map(a => <li key={a}>{a}</li>)}</ul>
      <p className="wf-muted">Indicative results. Thresholds marked provisional stay provisional until approved.</p></section>
  </>;
}
function Explainer({ response }) {
  const [out, setOut] = useState(null), [error, setError] = useState(''), [working, setWorking] = useState(false), [progress, setProgress] = useState(null);
  const [question, setQuestion] = useState(''), [confidential, setConfidential] = useState(false), [history, setHistory] = useState([]);
  const go = async q => {
    setError(''); setWorking(true);
    try {
      const r = await explain(response, { question: q || undefined, confidential, onProgress: p => setProgress(p < 1 ? p : null) });
      if (q) setHistory(h => [...h, { q, ...r }]); else setOut(r);
      if (q) setQuestion('');
    } catch (e) { setError(msg(e)); } finally { setWorking(false); setProgress(null); }
  };
  return <section className="wf-panel hy-feature"><header><div><h2>Explain this result</h2>
    <p>Firebase AI Logic hybrid inference: on this device when Gemini Nano is available, Gemini in the cloud otherwise. Every number in an answer is checked against the analysis; answers with numbers that are not in it are retried once, then refused.</p></div></header>
    <label className="wf-check"><input type="checkbox" checked={confidential} onChange={e => setConfidential(e.target.checked)} /> Keep it on this device (no cloud fallback)</label>
    <div className="wf-actions"><button className="wf-primary" disabled={working} onClick={() => go('')}>Summarise for the design team</button></div>
    <Progress value={progress} />{working && <p className="wf-busy" role="status">Thinking…</p>}
    {error && <p className="wf-message error" role="alert">{error}</p>}
    {out && <Answer a={out} />}
    {history.map((h, i) => <div key={i} className="wf-chat"><b>{h.q}</b><Answer a={h} /></div>)}
    <form onSubmit={e => { e.preventDefault(); if (question.trim()) go(question.trim()); }}><label>Ask about the result<input value={question} onChange={e => setQuestion(e.target.value)} placeholder="Which permit conditions does the baseline fail?" /></label>
      <button disabled={working || !question.trim()}>Ask</button></form>
  </section>;
}
function Answer({ a }) {
  return <div className="hy-answer"><SourceBadge source={a.source} ms={a.ms} />{a.retried && <small> · retried once to match the evidence</small>}
    {a.refused ? <p className="wf-message">{a.note}</p> : <div className="wf-explanation">{a.text.split('\n').filter(Boolean).map((l, i) => <p key={i}>{l.replace(/^\s*[*-]\s*/, '• ')}</p>)}</div>}</div>;
}

// ---------- 5. Report ----------
function ReportStep({ ws, state, act, busy, demo }) {
  const open = async lang => { const blob = await ws.reportFile(lang); const url = URL.createObjectURL(blob); window.open(url, '_blank', 'noopener'); setTimeout(() => URL.revokeObjectURL(url), 60000); };
  if (demo) return <p className="wf-empty">Reports are built by the engine; in the online demo, see the sample report in the repository (ai-engine/case_studies/new_cairo_nc01/phase1_results).</p>;
  if (!state.lastRun) return <p className="wf-empty">Run the analysis first.</p>;
  return <section className="wf-panel"><h2>Reports</h2><p className="wf-muted">PDF built by the engine; the backend checks its size and SHA-256 before serving it.</p>
    {[['en', 'English'], ['ar', 'Arabic']].map(([lang, label]) => <div key={lang} className="wf-download-row"><b>{label}</b>
      {state.reports?.[lang] ? <><small>{num(state.reports[lang].bytes / 1024, 0)} KB · sha256 {state.reports[lang].sha256?.slice(0, 12)}…</small><button onClick={() => act('Opening…', () => open(lang))}>Open PDF</button></> : <small>not built yet</small>}
      <button disabled={!!busy} onClick={() => act(`Building the ${label} report…`, () => ws.report(lang), `${label} report ready.`)}>Build</button></div>)}
  </section>;
}
