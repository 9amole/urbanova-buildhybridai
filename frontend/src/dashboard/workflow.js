import { api } from '../api';
import { DEMO_PROJECT_ID } from '../demoWorkflow';

export const STEPS = [['overview', '1 · Site'], ['inputs', '2 · Inputs'], ['rules', '3 · Planning rules'],
  ['readiness', '4 · Readiness'], ['scenarios', '5 · Scenarios'], ['analysis', '6 · Run analysis'],
  ['results', '7 · Results'], ['compare', '8 · Compare'],
  ['report', '9 · Report'], ['summary', '10 · Dashboard'],
  // The contract 2.0 engine workspace needs the engine service, which the hosted server does not run.
  ...(import.meta.env.VITE_HOSTED === 'true' ? [] : [['engine-plan', 'Engine (contract 2.0)']])];
export const projectHref = (id, step = 'setup', runId) => `#/${id === DEMO_PROJECT_ID ? 'demo' : `dashboard/${id}`}/${step}${runId?`?run=${encodeURIComponent(runId)}`:''}`;
export async function science(path, body, method) {
  const form = body instanceof FormData ? [...body.entries()] : null;
  return (await api.workflow(path, { body: form ? undefined : body, form,
    method: method || (body === undefined ? 'GET' : 'POST') })).payload;
}
export async function downloadScience(path, name) {
  const { payload } = await api.workflow(path, { raw: true });
  const url = URL.createObjectURL(payload);
  const a = document.createElement('a'); a.href = url; a.download = name; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 5000);
}
export const dateLabel = (value) => value ? new Date(value).toLocaleString() : 'Not yet';
export const numberLabel = (value, digits = 2) => typeof value === 'number'
  ? value.toLocaleString(undefined, { maximumFractionDigits: digits }) : '—';
export const metricLabel = (m) => m?.state === 'available' && m.value != null
  ? `${numberLabel(m.value)} ${m.unit || ''}` : 'Not available';
export function objectivesOf(project) {
  try { const value = JSON.parse(project.analysisObjective); return Array.isArray(value) ? value : ['main_concerns']; }
  catch { return ['main_concerns']; }
}
export function boundaryOf(text) {
  if (!text?.trim()) return null;
  const data = JSON.parse(text);
  const geom = data.type === 'Feature' ? data.geometry : data.type === 'FeatureCollection'
    ? data.features.find(f => ['Polygon', 'MultiPolygon'].includes(f.geometry?.type))?.geometry : data;
  if (!['Polygon', 'MultiPolygon'].includes(geom?.type)) throw new Error('Use a Polygon or MultiPolygon boundary.');
  return geom;
}
