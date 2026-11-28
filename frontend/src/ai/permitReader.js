// Read a planning-permit PDF in the browser and turn it into candidate planning rules with Firebase AI Logic.
// With "confidential" on, the PDF text never leaves this device: pdf.js reads it locally and the request runs
// ONLY_ON_DEVICE (Gemini Nano). Every rule must quote the document word for word; quotes we can't find are dropped.
import * as pdfjs from 'pdfjs-dist';
import workerUrl from 'pdfjs-dist/build/pdf.worker.min.mjs?url';
import { prepare, generate } from './hybrid';

pdfjs.GlobalWorkerOptions.workerSrc = workerUrl;

export const RULE_TYPES = {
  max_building_coverage_pct: { label: 'Maximum building coverage', unit: '%' },
  max_height_m: { label: 'Maximum building height', unit: 'm' },
  max_floors: { label: 'Maximum number of floors', unit: 'floors' },
  min_setback_m: { label: 'Minimum setback', unit: 'm' },
  min_green_space_pct: { label: 'Minimum green space', unit: '%' },
  plot_area_m2: { label: 'Plot area', unit: 'm²' },
};

const SCHEMA = {
  type: 'object',
  properties: {
    rules: {
      type: 'array',
      items: {
        type: 'object',
        properties: {
          rule_type: { type: 'string', enum: Object.keys(RULE_TYPES) },
          value: { type: 'number' },
          page: { type: 'integer' },
          exact_text: { type: 'string' },
        },
        required: ['rule_type', 'value', 'page', 'exact_text'],
      },
    },
  },
  required: ['rules'],
};

export async function readPdfText(file, { maxPages = 12 } = {}) {
  let doc;
  try { doc = await pdfjs.getDocument({ data: await file.arrayBuffer() }).promise; }
  catch (e) { throw new Error(`This file could not be read as a PDF${e?.message ? ` (${e.message})` : ''}.`); }
  const pages = [];
  for (let i = 1; i <= Math.min(doc.numPages, maxPages); i++) {
    const content = await (await doc.getPage(i)).getTextContent();
    pages.push(content.items.map(it => it.str).join(' ').replace(/\s+/g, ' ').trim());
  }
  return { pages, pageCount: doc.numPages, truncated: doc.numPages > maxPages };
}

function prompt(pages) {
  const text = pages.map((t, i) => `[PAGE ${i + 1}]\n${t}`).join('\n\n');
  return `You extract planning conditions from a building-permit letter for an urban planner.
Return JSON only. For each condition of these types, give rule_type, the numeric value, the page number, and exact_text:
the sentence copied WORD FOR WORD from the document.
Types: max_building_coverage_pct (percent of plot), max_height_m (metres), max_floors (count; "G+3" means 4 floors),
min_setback_m (metres), min_green_space_pct (percent), plot_area_m2 (square metres; hectares x 10000).
Do not guess. If a type is not in the document, leave it out. Never invent a sentence.

DOCUMENT:
${text}`;
}

const norm = s => String(s).toLowerCase().replace(/[^\p{L}\p{N}%.+]+/gu, ' ').trim();

/** Keep only rules whose quote is really on that page and whose value appears in the quote. */
export function checkRules(rules, pages) {
  const kept = [], dropped = [];
  for (const r of rules || []) {
    const page = pages[(r.page || 0) - 1];
    const quoteOk = page && norm(page).includes(norm(r.exact_text).slice(0, 200));
    const nums = (String(r.exact_text).match(/\d+(?:[.,]\d+)?/g) || []).map(n => Number(n.replace(',', '.')));
    const g = /G\s*\+\s*(\d+)/i.exec(r.exact_text);
    const ha = /(\d+(?:[.,]\d+)?)\s*(?:ha|hectares?)/i.exec(r.exact_text);
    const valueOk = nums.includes(r.value) || (g && Number(g[1]) + 1 === r.value)
      || (ha && Math.abs(Number(ha[1].replace(',', '.')) * 10000 - r.value) < 1);
    if (RULE_TYPES[r.rule_type] && quoteOk && valueOk && Number.isFinite(r.value)) kept.push(r);
    else dropped.push({ ...r, why: !quoteOk ? 'quote not found on that page' : 'value not in the quote' });
  }
  return { kept, dropped };
}

/**
 * Start from a click handler. Returns { rules, dropped, source, ms, pageCount, truncated }.
 * `confidential` true → on-device only.
 */
export async function extractRules(file, { confidential, onProgress, onStage } = {}) {
  const task = { confidential, preferCloud: false };
  const model = await prepare(task, { schema: SCHEMA, onProgress }); // first, while the click still counts
  onStage?.('Reading the PDF in your browser…');
  const { pages, pageCount, truncated } = await readPdfText(file);
  if (!pages.some(Boolean)) throw new Error('This PDF has no text layer (it may be a scan). Use the engine extraction, which reads scans by OCR.');
  onStage?.(confidential ? 'Finding conditions on this device…' : 'Finding conditions…');
  const out = await generate(model, task, prompt(pages), { schema: SCHEMA });
  const { kept, dropped } = checkRules(out.json?.rules, pages);
  const seen = new Set();
  const rules = kept.filter(r => { const k = `${r.rule_type}|${r.value}`; if (seen.has(k)) return false; seen.add(k); return true; });
  return { rules, dropped, source: out.source, ms: out.ms, pageCount, truncated, document: file.name };
}
