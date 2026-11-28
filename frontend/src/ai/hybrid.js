// One entry point for every AI call in the app: Firebase AI Logic hybrid inference.
// On-device (Gemini Nano through Chrome's Prompt API) when it is available, Gemini in the cloud otherwise,
// and never the cloud for a task the user marked confidential.
import { getGenerativeModel, InferenceMode, InferenceSource } from 'firebase/ai';
import { ai, settings } from '../firebase';

export class HybridError extends Error {
  constructor(code, message) { super(message); this.code = code; }
}

// Chrome's Prompt API state, for the UI: available | downloadable | downloading | unavailable | unsupported.
export async function deviceModelState() {
  const LM = globalThis.LanguageModel;
  if (!LM?.availability) return 'unsupported';
  const timeout = new Promise(resolve => setTimeout(() => resolve('unavailable'), 4000));
  try { return await Promise.race([LM.availability({ expectedInputs: [{ type: 'text', languages: ['en'] }], expectedOutputs: [{ type: 'text', languages: ['en'] }] }), timeout]); }
  catch { return 'unavailable'; }
}

const listeners = new Set();
export const usage = { on_device: 0, in_cloud: 0 };
export function onUsage(fn) { listeners.add(fn); return () => listeners.delete(fn); }
function record(source) { usage[source] = (usage[source] || 0) + 1; listeners.forEach(fn => fn({ ...usage })); }

function modeFor({ confidential, preferCloud }) {
  if (confidential) return InferenceMode.ONLY_ON_DEVICE;
  return preferCloud ? InferenceMode.PREFER_IN_CLOUD : InferenceMode.PREFER_ON_DEVICE;
}

async function modelFor(task, schema) {
  if (!ai) throw new HybridError('not_configured', 'Firebase is not configured for this build (see frontend/.env.example).');
  const s = await settings();
  const generationConfig = schema ? { responseMimeType: 'application/json', responseJsonSchema: schema } : {};
  return getGenerativeModel(ai, {
    mode: modeFor(task),
    onDeviceParams: {
      createOptions: { expectedInputs: [{ type: 'text', languages: ['en'] }], expectedOutputs: [{ type: 'text', languages: ['en'] }] },
      ...(schema ? { promptOptions: { responseConstraint: schema } } : {}),
    },
    inCloudParams: { model: s.cloud_model, generationConfig: { temperature: 0.1, ...generationConfig } },
  });
}

/**
 * Prepare the on-device model. Chrome requires this on a user gesture, so call it first thing in a click handler.
 * Returns the model to pass to `generate`, so the gesture and the request use the same instance.
 */
export async function prepare(task, { schema, onProgress } = {}) {
  const model = await modelFor(task, schema);
  try { await model.initializeDeviceModel?.(p => onProgress?.(p)); }
  catch (e) { if (task.confidential) throw new HybridError('device_unavailable', deviceMessage(e)); }
  return model;
}

function deviceMessage(e) {
  return 'The on-device model is not available in this browser, and this document is marked confidential, '
    + 'so it was not sent to the cloud. Use Chrome 139+ on desktop with Gemini Nano enabled, '
    + `or switch "Confidential" off to allow the cloud fallback.${e?.message ? ` (${e.message})` : ''}`;
}

/**
 * Run one single-turn prompt. `task` = { confidential, preferCloud }.
 * Returns { text, json, source: 'on_device' | 'in_cloud', ms }.
 */
export async function generate(model, task, prompt, { schema } = {}) {
  const t0 = performance.now();
  let res;
  try {
    res = await model.generateContent(prompt);
  } catch (e) {
    if (task.confidential) throw new HybridError('device_unavailable', deviceMessage(e));
    throw new HybridError('ai_failed', `The AI request failed: ${e?.message || e}`);
  }
  const response = res.response;
  const source = response.inferenceSource
    || (task.confidential ? InferenceSource.ON_DEVICE : InferenceSource.IN_CLOUD);
  if (task.confidential && source !== InferenceSource.ON_DEVICE) {
    // Belt and braces: ONLY_ON_DEVICE should make this impossible.
    throw new HybridError('privacy_violation', 'A confidential request did not run on the device; the answer was discarded.');
  }
  record(source);
  const text = response.text();
  let json;
  if (schema) {
    try { json = JSON.parse(stripFences(text)); }
    catch { throw new HybridError('bad_json', 'The model did not return valid JSON.'); }
  }
  return { text, json, source, ms: Math.round(performance.now() - t0) };
}

const stripFences = t => t.trim().replace(/^```(?:json)?\s*/i, '').replace(/```\s*$/, '');

export const sourceLabel = s => (s === 'on_device' ? 'On device · private' : 'Cloud · Gemini');
