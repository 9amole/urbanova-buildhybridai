// Explain an analysis result to a planner with Firebase AI Logic hybrid inference.
// Short summaries prefer the on-device model; the answer may only use numbers from the evidence pack,
// otherwise it is retried once with a short note (the same rule as the engine's validator), then refused.
import { prepare, generate } from './hybrid';
import { buildPack, unsupportedNumbers } from './evidence';

const RULES = `Rules: use ONLY facts and numbers from the EVIDENCE. Copy numbers exactly as written there.
If the evidence does not answer, say so. Results are indicative and thresholds are provisional; say that when relevant.
Plain English for an architect or planner. No more than 8 short bullet points or 150 words.`;

function summaryPrompt(pack) {
  return `You are URBANOVA's assistant. Summarise this urban-heat analysis for the design team:
what fails the planning conditions, the main heat and shade problems, and what the alternative design changes.
${RULES}

EVIDENCE:
${JSON.stringify(pack)}`;
}
function questionPrompt(pack, question) {
  return `You are URBANOVA's assistant. Answer the planner's question about this analysis.
${RULES}

EVIDENCE:
${JSON.stringify(pack)}

QUESTION: ${question}`;
}

export async function grounded(model, task, text, pack, question) {
  let out = await generate(model, task, text);
  let bad = unsupportedNumbers(out.text, pack, question);
  let retried = false;
  if (bad.length) {
    retried = true;
    out = await generate(model, task, `${text}\n\nNOTE: a previous answer used numbers that are not in the evidence (${bad.slice(0, 6).join(', ')}). Use only numbers from the EVIDENCE.`);
    bad = unsupportedNumbers(out.text, pack, question);
  }
  if (bad.length) {
    return { ...out, text: '', refused: true, note: `The answer used numbers that are not in the analysis (${bad.slice(0, 6).join(', ')}), so it is not shown.` };
  }
  return { ...out, retried };
}

/** Call from a click handler. */
export async function explain(response, { question, confidential = false, onProgress } = {}) {
  const pack = buildPack(response);
  if (!pack) throw new Error('There is no analysis result to explain yet.');
  const task = { confidential, preferCloud: false };
  const model = await prepare(task, { onProgress });
  const text = question ? questionPrompt(pack, question) : summaryPrompt(pack);
  return grounded(model, task, text, pack, question || '');
}
