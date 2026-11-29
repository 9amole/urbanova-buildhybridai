/**
 * Urbanova API client.
 *
 * Thin wrapper around the project's REST API: base-URL resolution, JSON handling,
 * RFC 7807 ProblemDetails errors, session persistence and a single silent
 * token refresh. Every response shape here is taken from the backend controllers
 * (see backend/docs/api.md and backend/request.http) — nothing is invented.
 */
import { isDemo, demoWorkflow, demoProject, DEMO_PROJECT_ID } from './demoWorkflow';
import { API } from './config';
import { errorText, normalizeApiProblem } from './apiErrors';

const cfg = Object.assign({
  apiBaseUrl: API.baseUrl,
  devApiBaseUrl: API.devBaseUrl,
  sessionStorageKey: API.sessionKey,
  requestTimeoutMs: API.timeoutMs,
}, window.URBANOVA_CONFIG || {});

// --- API base URL -----------------------------------------------------------
const isLoopback = (h) => h === 'localhost' || h === '127.0.0.1' || h === '::1' || h === '[::1]';
const devApi = (() => { try { return new URL(cfg.devApiBaseUrl); } catch { return null; } })();
const devOrigin = devApi ? devApi.origin : '';

const resolveBaseUrl = () => {
  // An explicit setting always wins ('' = same origin, or a pinned API host).
  if (cfg.apiBaseUrl !== null && cfg.apiBaseUrl !== undefined) return String(cfg.apiBaseUrl).replace(/\/+$/, '');
  if (!devApi) return '';
  // Opened from disk (file://): the page cannot be served by the API, so use the local one.
  if (location.protocol !== 'http:' && location.protocol !== 'https:') return devOrigin;
  // Page already served by the API host (any loopback spelling) → same origin.
  const sameHostAndPort = location.hostname === devApi.hostname && location.port === devApi.port;
  return isLoopback(location.hostname) && !sameHostAndPort ? devOrigin : '';
};
const baseUrl = resolveBaseUrl();

// --- session (persisted token pair) -----------------------------------------
// "Keep me logged in" → localStorage (survives closing the browser);
// otherwise sessionStorage (this tab only). `persistent` remembers which one holds the session.
const listeners = new Set();
let persistent = true;
let session = readSession();

function readSession() {
  try {
    for (const [store, isPersistent] of [[localStorage, true], [sessionStorage, false]]) {
      const raw = store.getItem(cfg.sessionStorageKey);
      const parsed = raw ? JSON.parse(raw) : null;
      if (parsed && typeof parsed === 'object' && parsed.accessToken) { persistent = isPersistent; return parsed; }
    }
    return null;
  } catch {
    return null; // no storage access (private mode) → anonymous
  }
}

function writeSession(next) {
  const before = session ? JSON.stringify(session) : null;
  const after = next ? JSON.stringify(next) : null;
  if (before === after) return;
  session = next;
  try {
    localStorage.removeItem(cfg.sessionStorageKey);
    sessionStorage.removeItem(cfg.sessionStorageKey);
    if (next) (persistent ? localStorage : sessionStorage).setItem(cfg.sessionStorageKey, after);
  } catch { /* keep the session in memory for this tab */ }
  listeners.forEach((fn) => { try { fn(session); } catch (e) { console.error(e); } });
}

/** AuthResponse → the subset worth persisting. */
const toSession = (r) => ({
  accessToken: r.accessToken,
  refreshToken: r.refreshToken,
  expiresAtUtc: r.expiresAtUtc,
  userId: r.userId,
  email: r.email,
  displayName: r.displayName ?? null,
});

// --- errors (RFC 7807 ProblemDetails) ---------------------------------------
export class ApiError extends Error {
  constructor({ status, code, title, detail, traceId, fieldErrors }) {
    const message = errorText(detail) || errorText(title) || `Request failed (HTTP ${status}).`;
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code || (status === 0 ? 'NETWORK_ERROR' : status === 429 ? 'RATE_LIMITED' : null);
    this.title = title || null;
    this.detail = errorText(detail) || null;
    this.traceId = traceId || null;
    this.fieldErrors = fieldErrors || {}; // { Email: ['...'], Password: ['...'] }
  }
  get isNetwork() { return this.status === 0; }
  get isValidation() { return Object.keys(this.fieldErrors).length > 0; }
}

const NEUTRAL_REGISTRATION =
  'If this email address is new to Urbanova, your account has been created. Sign in to continue.';

const toApiError = (res, payload) => {
  const problem = payload && typeof payload === 'object' ? payload : {};
  const normalized = normalizeApiProblem(payload);
  return new ApiError({
    status: res.status,
    code: problem.code ?? null,
    title: problem.title ?? res.statusText,
    detail: normalized.detail || null,
    traceId: problem.traceId ?? null,
    fieldErrors: normalized.fieldErrors,
  });
};

const readPayload = async (res) => {
  if (res.status === 204) return null;
  const type = res.headers.get('content-type') || '';
  const text = await res.text();
  if (!text) return null;
  if (!type.includes('json')) return text;
  try { return JSON.parse(text); } catch { return null; }
};

// --- transport ----------------------------------------------------------------
/**
 * Performs one API call and returns { status, payload }. Throws ApiError on any
 * non-2xx answer, on network failure and on timeout. Authenticated calls retry
 * once after a silent POST /api/auth/refresh when the access token expired.
 */
async function send(path, { method = 'GET', body, auth = false, retry = true, raw = false, timeoutMs = cfg.requestTimeoutMs } = {}) {
  const isFormData = typeof FormData !== 'undefined' && body instanceof FormData;
  const headers = { Accept: 'application/json' };
  if (body !== undefined && !isFormData) headers['Content-Type'] = 'application/json';
  if (auth && session?.accessToken) headers.Authorization = `Bearer ${session.accessToken}`;

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  let res;
  try {
    res = await fetch(`${baseUrl}${path}`, {
      method,
      headers,
      signal: controller.signal,
      body: isFormData ? body : (body === undefined ? undefined : JSON.stringify(body)),
    });
  } catch (err) {
    const where = baseUrl || location.origin;
    throw new ApiError({
      status: 0,
      code: 'NETWORK_ERROR',
      title: 'Network error',
      detail: err && err.name === 'AbortError'
        ? `The Urbanova API at ${where} did not answer within ${Math.round(timeoutMs / 1000)}s.`
        : `Cannot reach the Urbanova API at ${where}. Start the backend (dotnet run --project src/Urbanova.Api) and make sure this origin is allowed.`,
    });
  } finally {
    clearTimeout(timer);
  }

  if (res.status === 401 && auth && retry && session?.refreshToken) {
    if (await refresh().catch(() => false)) return send(path, { method, body, auth, retry: false, raw, timeoutMs });
  }

  const payload = raw && res.ok ? await res.blob() : await readPayload(res);
  if (!res.ok) throw toApiError(res, payload);
  return { status: res.status, payload, headers: Object.fromEntries(res.headers.entries()) };
}

// --- endpoints (existing backend routes only) ----------------------------------
/** POST /api/auth/register — 201 issues tokens; 202 is the neutral email-taken answer. */
async function register({ email, password, displayName }) {
  const { status, payload } = await send('/api/auth/register', {
    method: 'POST',
    body: { email, password, displayName: displayName || null },
  });

  if (status === 202) return { signedIn: false, message: payload?.message || NEUTRAL_REGISTRATION };

  writeSession(toSession(payload));
  return { signedIn: true, auth: session };
}

/** POST /api/auth/login — 200 AuthResponse (401 INVALID_CREDENTIALS / 423 ACCOUNT_LOCKED). remember=false keeps the session in this tab only. */
async function login({ email, password, remember = true }) {
  const { payload } = await send('/api/auth/login', { method: 'POST', body: { email, password } });
  persistent = remember !== false;
  writeSession(toSession(payload));
  return session;
}

/** POST /api/auth/google — .NET-only Google ID token exchange; 200 AuthResponse. The Google token is sent ONLY to .NET, never stored/logged, never Python. remember=false keeps session in this tab only. */
async function googleLogin({ idToken, remember = true }) {
  const { payload } = await send('/api/auth/google', { method: 'POST', body: { idToken } });
  persistent = remember !== false;
  writeSession(toSession(payload));
  return session;
}

/** GET /api/auth/me — validates the stored token and returns the profile. */
async function me() {
  const { payload } = await send('/api/auth/me', { auth: true });
  if (session) {
    writeSession({
      ...session,
      userId: payload.userId ?? session.userId,
      email: payload.email ?? session.email,
      displayName: payload.displayName ?? session.displayName,
    });
  }
  return payload;
}

/** POST /api/auth/refresh — rotates the token pair; clears the session when it fails. */
// Refresh tokens are single-use, so concurrent callers (React StrictMode mounts the
// session-restore effect twice in development) must share one rotation instead of
// racing — the loser of the race would see 401 and clear a healthy session.
let refreshInFlight = null;
function refresh() {
  if (!session?.refreshToken) return false;
  if (!refreshInFlight) refreshInFlight = doRefresh().finally(() => { refreshInFlight = null; });
  return refreshInFlight;
}

async function doRefresh() {
  try {
    const { payload } = await send('/api/auth/refresh', {
      method: 'POST',
      body: { refreshToken: session.refreshToken },
      retry: false,
    });
    writeSession(toSession({ ...payload, displayName: session.displayName }));
    return true;
  } catch (err) {
    // A refused rotation means this session is over. (The backend has no revoke
    // endpoint — signing out is client-side.)
    if (err instanceof ApiError && err.status === 401) writeSession(null);
    return false;
  }
}

function signOut() {
  // additionally tell Google Identity Services not to auto-select on next load (safe if GIS absent)
  if (typeof window !== 'undefined') window.google?.accounts?.id?.disableAutoSelect?.();
  writeSession(null);
}

/** POST /api/auth/register-with-company — creates user + company + sends OTP */
async function registerWithCompany(payload) {
  const { status, payload: resPayload } = await send('/api/auth/register-with-company', {
    method: 'POST',
    body: payload,
  });
  return { status, ...resPayload };
}

/**
 * POST /api/organizations/invitations/{token}/accept — joins the organization behind the
 * invitation. Requires a session; the backend rejects tokens sent to another email address.
 */
async function acceptInvitation(token) {
  const { payload } = await send(
    `/api/organizations/invitations/${encodeURIComponent(token)}/accept`,
    { method: 'POST', auth: true },
  );
  return payload;
}

/** POST /api/auth/verify-email/otp — verifies 6-digit OTP */
async function verifyEmailOtp({ email, code }) {
  const { payload } = await send('/api/auth/verify-email/otp', {
    method: 'POST',
    body: { email, code },
  });
  return payload;
}

/** POST /api/auth/resend-verification — resends verification OTP */
async function resendVerification({ email }) {
  const { payload } = await send('/api/auth/resend-verification', {
    method: 'POST',
    body: { email },
  });
  return payload;
}

/** POST /api/auth/forgot-password */
async function forgotPassword({ email }) {
  const { payload } = await send('/api/auth/forgot-password', {
    method: 'POST',
    body: { email },
  });
  return payload;
}

/** POST /api/auth/reset-password */
async function resetPassword({ token, newPassword, confirmPassword }) {
  const { payload } = await send('/api/auth/reset-password', {
    method: 'POST',
    body: { token, newPassword, confirmPassword },
  });
  return payload;
}

// --- Projects -----------------------------------------------------------------
async function getProjects({ page = 1, pageSize = 50 } = {}) {
  const { payload } = await send(`/api/projects?page=${page}&pageSize=${pageSize}`, { auth: true });
  return payload;
}

async function getProject(id) {
  if (isDemo() && id === DEMO_PROJECT_ID) return demoProject();
  const { payload } = await send(`/api/projects/${id}`, { auth: true });
  return payload;
}

async function createProject({ name, description, site, projectType, analysisObjective, syntheticData = false }) {
  const { payload } = await send('/api/projects', {
    method: 'POST',
    auth: true,
    body: { name, description: description || null, site: site || null, projectType, analysisObjective, syntheticData },
  });
  return payload;
}

async function updateProject(id, { name, description, status, site, rowVersion, projectType, analysisObjective, syntheticData = false }) {
  const { payload } = await send(`/api/projects/${id}`, {
    method: 'PUT',
    auth: true,
    body: { name, description: description || null, status: status || null, site: site || null, rowVersion: rowVersion || null, projectType, analysisObjective, syntheticData },
  });
  return payload;
}

async function deleteProject(id) {
  await send(`/api/projects/${id}`, { method: 'DELETE', auth: true });
  return true;
}

// --- Files & Geometry ---------------------------------------------------------
async function getProjectFiles(projectId) {
  const { payload } = await send(`/api/projects/${projectId}/files`, { auth: true });
  return payload;
}

async function uploadProjectFile(projectId, file) {
  const fd = new FormData();
  fd.append('file', file);
  const { payload } = await send(`/api/projects/${projectId}/files`, {
    method: 'POST',
    auth: true,
    body: fd,
  });
  return payload;
}

async function validateFile(fileId) {
  const { payload } = await send(`/api/files/${fileId}/validate`, { method: 'POST', auth: true });
  return payload;
}

async function extractGeometry(fileId) {
  const { payload } = await send(`/api/files/${fileId}/extract-geometry`, { method: 'POST', auth: true });
  return payload;
}

async function deleteFile(fileId) {
  await send(`/api/files/${fileId}`, { method: 'DELETE', auth: true });
  return true;
}

// --- Analysis / Heat Simulation -----------------------------------------------
async function runAnalysis(projectId, { fileId, parameters = {} }) {
  const { payload } = await send(`/api/projects/${projectId}/analysis`, {
    method: 'POST',
    auth: true,
    body: { fileId, parameters },
  });
  return payload;
}

async function getAnalysis(runId) {
  const { payload } = await send(`/api/analysis/${runId}`, { auth: true });
  return payload;
}

// --- Scenarios ----------------------------------------------------------------
async function getScenarios(projectId) {
  const { payload } = await send(`/api/projects/${projectId}/scenarios`, { auth: true });
  return payload;
}

async function createScenario(projectId, { name, baseAnalysisRunId, parentScenarioId, parameters = {} }) {
  const { payload } = await send(`/api/projects/${projectId}/scenarios`, {
    method: 'POST',
    auth: true,
    body: { name, baseAnalysisRunId: baseAnalysisRunId || null, parentScenarioId: parentScenarioId || null, parameters },
  });
  return payload;
}

async function analyzeScenario(scenarioId, { fileId } = {}) {
  const { payload } = await send(`/api/scenarios/${scenarioId}/analyze`, {
    method: 'POST',
    auth: true,
    body: { fileId: fileId || null },
  });
  return payload;
}

// --- Comparison ---------------------------------------------------------------
async function getComparison(projectId, { baselineId, alternativeId }) {
  const { payload } = await send(`/api/projects/${projectId}/comparison?baselineId=${baselineId}&alternativeId=${alternativeId}`, { auth: true });
  return payload;
}

// --- Recommendations ----------------------------------------------------------
async function getRecommendations(projectId, { runId } = {}) {
  const q = runId ? `?runId=${runId}` : '';
  const { payload } = await send(`/api/projects/${projectId}/recommendations${q}`, { auth: true });
  return payload;
}

// --- Reports ------------------------------------------------------------------
async function generateReport(projectId, { format = 'Html', baselineScenarioId, alternativeScenarioId } = {}) {
  const { payload } = await send(`/api/projects/${projectId}/reports`, {
    method: 'POST',
    auth: true,
    body: {
      format: format || 'Html',
      baselineScenarioId: baselineScenarioId || null,
      alternativeScenarioId: alternativeScenarioId || null,
    },
  });
  return payload;
}

async function getReport(reportId) {
  const { payload } = await send(`/api/reports/${reportId}`, { auth: true });
  return payload;
}

async function getReportFile(reportId) {
  const { payload } = await send(`/api/reports/${reportId}/file`, { auth: true });
  return payload;
}

// --- NASA Trend Detective & AI ------------------------------------------------
async function getDetectiveCatalog() {
  const { payload } = await send('/api/detective/catalog');
  return payload;
}

async function getDetectiveTrend({ lat, lon, variable, start_year = 1981, end_year = null, deseasonalise = true }) {
  const { payload } = await send('/api/detective/trend', {
    method: 'POST',
    body: { lat, lon, variable, start_year, end_year, deseasonalise },
  });
  return payload;
}

async function getDetectiveMap({ lat, lon, variable, start_year = 1981, end_year = null }) {
  const { payload } = await send('/api/detective/map', {
    method: 'POST',
    body: { lat, lon, variable, start_year, end_year },
  });
  return payload;
}

async function getDetectiveValidation() {
  const { payload } = await send('/api/detective/validation');
  return payload;
}

async function getAiMeta() {
  const { payload } = await send('/api/ai/meta');
  return payload;
}

async function getAiInsights(runId) {
  const { payload } = await send(`/api/ai/analysis-runs/${runId}/insights`, {
    method: 'POST',
    auth: true,
  });
  return payload;
}

async function askAi(runId, question) {
  const { payload } = await send(`/api/ai/analysis-runs/${runId}/ask`, {
    method: 'POST',
    auth: true,
    body: { question },
  });
  return payload;
}

async function postAiChat(runId, question) {
  const { payload } = await send(`/api/ai/analysis-runs/${runId}/chat`, {
    method: 'POST',
    auth: true,
    body: { question },
  });
  return payload;
}

export const api = {
  workflow: async (path, options = {}) => {
    if (isDemo()) return demoWorkflow(path, options);
    if (!/^\/(?!\/)/.test(path) || /[\\#]/.test(path) || path.includes('..')) throw new Error('Invalid workflow path.');
    let body = options.body;
    if (options.form) {
      body = new FormData();
      for (const [key, value] of options.form) body.append(key, value);
    }
    const isPublic = ['/meta', '/detective/catalog', '/detective/validation', '/detective/trend', '/detective/map', '/detective/suggest'].includes(path.split('?')[0]);
    return send(`/api/${isPublic ? 'workflow-public' : 'workflow'}${path}`, { method: options.method, body, auth: !isPublic || session !== null,
      raw: options.raw, timeoutMs: 600000 });
  },
  baseUrl,
  ApiError,
  get session() { return session; },
  get isSignedIn() { return session !== null; },
  /** Subscribe to session changes; returns an unsubscribe function. */
  onSessionChange(fn) { listeners.add(fn); return () => listeners.delete(fn); },
  /** Generic authenticated GET/POST helper for future pages (keeps error handling identical). */
  request: (path, options) => send(path, options).then((r) => r.payload),
  register,
  registerWithCompany,
  acceptInvitation,
  verifyEmailOtp,
  resendVerification,
  forgotPassword,
  resetPassword,
  login,
  googleLogin,
  me,
  refresh,
  signOut,
  // Projects & Workspace pipelines
  projects: {
    list: getProjects,
    get: getProject,
    create: createProject,
    update: updateProject,
    delete: deleteProject,
  },
  files: {
    list: getProjectFiles,
    upload: uploadProjectFile,
    validate: validateFile,
    extractGeometry,
    delete: deleteFile,
  },
  analysis: {
    run: runAnalysis,
    get: getAnalysis,
  },
  scenarios: {
    list: getScenarios,
    create: createScenario,
    analyze: analyzeScenario,
  },
  comparison: {
    compare: getComparison,
  },
  recommendations: {
    list: getRecommendations,
  },
  reports: {
    generate: generateReport,
    get: getReport,
    getFile: getReportFile,
  },
  detective: {
    catalog: getDetectiveCatalog,
    trend: getDetectiveTrend,
    map: getDetectiveMap,
    validation: getDetectiveValidation,
  },
  ai: {
    meta: getAiMeta,
    insights: getAiInsights,
    ask: askAi,
    chat: postAiChat,
  },
};
