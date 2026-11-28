// Normalize .NET ProblemDetails, FastAPI validation lists and provider error objects.
// Do not stringify error payloads: they can contain uploaded input or sensitive context.
export function errorText(value) {
  if (value == null) return '';
  if (typeof value === 'string') return value;
  if (Array.isArray(value)) return [...new Set(value.map(errorText).filter(Boolean))].join('; ');
  if (typeof value !== 'object') return String(value);
  const message = errorText(value.msg ?? value.message ?? value.detail ?? value.reason ?? value.title);
  if (message) {
    const path = Array.isArray(value.loc) ? value.loc.filter(p => !['body','query','path','header'].includes(p)).join('.') : '';
    return path ? `${path}: ${message}` : message;
  }
  return '';
}

export function normalizeApiProblem(payload) {
  const problem = payload && typeof payload === 'object' && !Array.isArray(payload) ? payload : {};
  const fieldErrors = {};
  for (const [field, messages] of Object.entries(problem.errors || {})) {
    const text = errorText(messages);
    if (text) fieldErrors[field] = [text];
  }
  if (Array.isArray(problem.detail)) {
    for (const issue of problem.detail) {
      if (!issue || typeof issue !== 'object') continue;
      const field = (issue.loc || []).filter(p => !['body','query','path','header'].includes(p)).join('.') || 'request';
      const message = errorText(issue.msg ?? issue.message);
      if (message) (fieldErrors[field] ||= []).push(message);
    }
  }
  return { detail: errorText(problem.detail) || Object.entries(fieldErrors).map(([k,v]) => `${k}: ${v.join('; ')}`).join('; ')
      || errorText(problem.error) || errorText(problem.message) || errorText(payload), fieldErrors };
}
