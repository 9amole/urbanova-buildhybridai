// Shared UI for the Firebase AI Logic hybrid features, used by the full project workflow
// (Planning rules, Results) and by the contract 2.0 engine workspace.
import { useEffect, useState } from 'react';
import { deviceModelState, onUsage, usage as initialUsage, sourceLabel } from './hybrid';
import { extractRules } from './permitReader';
import { explain } from './explainer';
import { appCheckState, firebaseConfigured } from '../firebase';
import '../styles/hybrid.css';

const msg = e => e?.detail || e?.message || 'Something went wrong.';

/** Where AI runs on this machine: on-device model state, App Check, and how many answers ran where. */
export function HybridStatus() {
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

export function DownloadProgress({ value }) { return value == null ? null : <progress max="1" value={value} aria-label="On-device model download" />; }

/**
 * Read a permit PDF with hybrid inference. `onRules(rules, out)` receives the checked rules
 * ({ rule_type, value, page, exact_text }) and must save them; it may return a message to show.
 */
export function PermitReaderPanel({ onRules, disabled, sample }) {
  const [confidential, setConfidential] = useState(true), [progress, setProgress] = useState(null), [stage, setStage] = useState('');
  const [result, setResult] = useState(null), [error, setError] = useState(''), [saved, setSaved] = useState('');
  const read = async file => {
    setError(''); setResult(null); setSaved(''); setProgress(null);
    try {
      const out = await extractRules(file, { confidential, onProgress: p => setProgress(p < 1 ? p : null), onStage: setStage });
      setResult(out);
      setStage('Saving the conditions as candidates…');
      const note = await onRules(out.rules, out);
      if (note) setSaved(note);
    } catch (e) { setError(msg(e)); }
    finally { setStage(''); setProgress(null); }
  };
  return <section className="wf-panel hy-feature">
    <header><div><h2>Read the permit letter on this device</h2>
      <p>Firebase AI Logic hybrid inference. With <b>Confidential</b> on, the PDF is read by pdf.js in your browser and the conditions are found by Gemini Nano on this device: the document never leaves it. With it off, the app falls back to Gemini in the cloud when the device has no model.</p></div><HybridStatus /></header>
    <label className="wf-check"><input type="checkbox" checked={confidential} onChange={e => setConfidential(e.target.checked)} /> Confidential document: on-device only</label>
    <label>Planning PDF<input type="file" accept="application/pdf" disabled={disabled || !!stage} onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) read(f); }} /></label>
    {sample}
    {stage && <p className="wf-busy" role="status">{stage}</p>}<DownloadProgress value={progress} />
    {error && <p className="wf-message error" role="alert">{error}</p>}
    {result && <div className="hy-result"><SourceBadge source={result.source} ms={result.ms} />
      <span> {result.rules.length} condition(s) found with their exact wording{result.dropped.length ? `; ${result.dropped.length} answer(s) dropped because the quote or value was not in the document` : ''}.</span>
      {result.truncated && <p className="wf-message">Only the first pages were read on the device. Upload the PDF on Inputs for the engine to read the rest.</p>}</div>}
    {saved && <p className="wf-message ok" role="status">{saved}</p>}
  </section>;
}

/** Explain an analysis (engine analyse response, or a workflow run adapted with `runAsResponse`). */
export function ExplainerPanel({ response }) {
  const [out, setOut] = useState(null), [error, setError] = useState(''), [working, setWorking] = useState(false), [progress, setProgress] = useState(null);
  const [question, setQuestion] = useState(''), [confidential, setConfidential] = useState(false), [history, setHistory] = useState([]);
  const go = async q => {
    setError(''); setWorking(true);
    try {
      const r = await explain(response, { question: q || undefined, confidential, onProgress: p => setProgress(p < 1 ? p : null) });
      if (q) { setHistory(h => [...h, { q, ...r }]); setQuestion(''); } else setOut(r);
    } catch (e) { setError(msg(e)); } finally { setWorking(false); setProgress(null); }
  };
  return <section className="wf-panel hy-feature"><header><div><h2>Explain this result (hybrid AI)</h2>
    <p>Firebase AI Logic hybrid inference: on this device when Gemini Nano is available, Gemini in the cloud otherwise. Every number in an answer is checked against the analysis; answers with numbers that are not in it are retried once, then refused.</p></div><HybridStatus /></header>
    <label className="wf-check"><input type="checkbox" checked={confidential} onChange={e => setConfidential(e.target.checked)} /> Keep it on this device (no cloud fallback)</label>
    <div className="wf-actions"><button className="wf-primary" disabled={working} onClick={() => go('')}>Summarise for the design team</button></div>
    <DownloadProgress value={progress} />{working && <p className="wf-busy" role="status">Thinking…</p>}
    {error && <p className="wf-message error" role="alert">{error}</p>}
    {out && <Answer a={out} />}
    {history.map((h, i) => <div key={i} className="wf-chat"><b>{h.q}</b><Answer a={h} /></div>)}
    <form onSubmit={e => { e.preventDefault(); if (question.trim()) go(question.trim()); }}><label>Ask about the result<input value={question} onChange={e => setQuestion(e.target.value)} placeholder="Which permit conditions does the design fail?" /></label>
      <button disabled={working || !question.trim()}>Ask</button></form>
  </section>;
}

function Answer({ a }) {
  return <div className="hy-answer"><SourceBadge source={a.source} ms={a.ms} />{a.retried && <small> · retried once to match the evidence</small>}
    {a.refused ? <p className="wf-message">{a.note}</p> : <div className="wf-explanation">{a.text.split('\n').filter(Boolean).map((l, i) => <p key={i}>{withBold(l.replace(/^\s*(?:[*-]|•)\s+/, '• '))}</p>)}</div>}</div>;
}

// Models answer in Markdown; show **bold** as bold and drop other stray asterisks (text only, no HTML injection).
function withBold(line) {
  return line.split(/(\*\*[^*]+\*\*)/g).filter(Boolean).map((part, i) =>
    part.startsWith('**') && part.endsWith('**') ? <b key={i}>{part.slice(2, -2)}</b> : part.replace(/\*/g, ''));
}

/** A workflow API run bundle (one design) in the shape of an engine analyse response, for the evidence pack. */
export function runAsResponse(bundle, name) {
  if (!bundle) return null;
  return { result: { status: bundle.run?.status, comparison: null, limitations: [], datasets: bundle.datasets || [],
    designs: [{ design_id: bundle.run?.scenario_id || 'site', design_name: name || (bundle.run?.scenario_id ? 'Design' : 'Site'),
      kind: bundle.run?.scenario_id ? 'design' : 'site', status: bundle.run?.status, modules: bundle.run?.module_status || {},
      metrics: bundle.metrics || [], findings: bundle.findings || [], hotspots: bundle.hotspots || [], recommendations: bundle.recommendations || [] }] } };
}
