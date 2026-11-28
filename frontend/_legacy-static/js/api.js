/**
 * Urbanova API client.
 *
 * Thin wrapper around the project's REST API: base-URL resolution, JSON handling,
 * RFC 7807 ProblemDetails errors, session persistence and a single silent
 * token refresh. Every response shape here is taken from the backend controllers
 * (see backend/docs/api.md and backend/request.http) — nothing is invented.
 */
(() => {
  const cfg = Object.assign({
    apiBaseUrl: null,
    devApiBaseUrl: 'http://localhost:5202',
    sessionStorageKey: 'urbanova.session',
    requestTimeoutMs: 20000,
  }, window.URBANOVA_CONFIG || {});

  // --- API base URL ---------------------------------------------------------
  const isLoopback = h => h === 'localhost' || h === '127.0.0.1' || h === '::1' || h === '[::1]';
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

  // --- session (persisted token pair) ---------------------------------------
  const listeners = new Set();
  let session = readSession();

  function readSession() {
    try {
      const raw = localStorage.getItem(cfg.sessionStorageKey);
      const parsed = raw ? JSON.parse(raw) : null;
      return parsed && typeof parsed === 'object' && parsed.accessToken ? parsed : null;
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
      if (next) localStorage.setItem(cfg.sessionStorageKey, after);
      else localStorage.removeItem(cfg.sessionStorageKey);
    } catch { /* keep the session in memory for this tab */ }
    listeners.forEach(fn => { try { fn(session); } catch (e) { console.error(e); } });
  }

  /** AuthResponse → the subset worth persisting. */
  const toSession = r => ({
    accessToken: r.accessToken,
    refreshToken: r.refreshToken,
    expiresAtUtc: r.expiresAtUtc,
    userId: r.userId,
    email: r.email,
    displayName: r.displayName ?? null,
  });

  // --- errors (RFC 7807 ProblemDetails) -------------------------------------
  class ApiError extends Error {
    constructor({ status, code, title, detail, traceId, fieldErrors }) {
      super(detail || title || `Request failed (HTTP ${status}).`);
      this.name = 'ApiError';
      this.status = status;
      this.code = code || (status === 0 ? 'NETWORK_ERROR' : status === 429 ? 'RATE_LIMITED' : null);
      this.title = title || null;
      this.detail = detail || null;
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
    return new ApiError({
      status: res.status,
      code: problem.code ?? null,
      title: problem.title ?? res.statusText,
      detail: problem.detail ?? (typeof payload === 'string' && payload ? payload : null),
      traceId: problem.traceId ?? null,
      fieldErrors: problem.errors ?? null,
    });
  };

  const readPayload = async res => {
    if (res.status === 204) return null;
    const type = res.headers.get('content-type') || '';
    const text = await res.text();
    if (!text) return null;
    if (!type.includes('json')) return text;
    try { return JSON.parse(text); } catch { return null; }
  };

  // --- transport ------------------------------------------------------------
  /**
   * Performs one API call and returns { status, payload }. Throws ApiError on any
   * non-2xx answer, on network failure and on timeout. Authenticated calls retry
   * once after a silent POST /api/auth/refresh when the access token expired.
   */
  async function send(path, { method = 'GET', body, auth = false, retry = true } = {}) {
    const headers = { Accept: 'application/json' };
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    if (auth && session?.accessToken) headers.Authorization = `Bearer ${session.accessToken}`;

    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), cfg.requestTimeoutMs);
    let res;
    try {
      res = await fetch(`${baseUrl}${path}`, {
        method,
        headers,
        signal: controller.signal,
        body: body === undefined ? undefined : JSON.stringify(body),
      });
    } catch (err) {
      const where = baseUrl || location.origin;
      throw new ApiError({
        status: 0,
        code: 'NETWORK_ERROR',
        title: 'Network error',
        detail: err && err.name === 'AbortError'
          ? `The Urbanova API at ${where} did not answer within ${Math.round(cfg.requestTimeoutMs / 1000)}s.`
          : `Cannot reach the Urbanova API at ${where}. Start the backend (dotnet run --project src/Urbanova.Api) and make sure this origin is allowed.`,
      });
    } finally {
      clearTimeout(timer);
    }

    if (res.status === 401 && auth && retry && session?.refreshToken) {
      if (await refresh().catch(() => false)) return send(path, { method, body, auth, retry: false });
    }

    const payload = await readPayload(res);
    if (!res.ok) throw toApiError(res, payload);
    return { status: res.status, payload };
  }

  // --- endpoints (existing backend routes only) -----------------------------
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

  /** POST /api/auth/login — 200 AuthResponse (401 INVALID_CREDENTIALS / 423 ACCOUNT_LOCKED). */
  async function login({ email, password }) {
    const { payload } = await send('/api/auth/login', { method: 'POST', body: { email, password } });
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
  async function refresh() {
    if (!session?.refreshToken) return false;
    try {
      const { payload } = await send('/api/auth/refresh', {
        method: 'POST',
        body: { refreshToken: session.refreshToken },
        retry: false,
      });
      writeSession(toSession({ ...payload, displayName: session.displayName }));
      return true;
    } catch (err) {
      // Refresh tokens are single-use: a refused rotation means this session is over.
      // (The backend has no revoke endpoint — signing out is client-side.)
      if (err instanceof ApiError && err.status === 401) writeSession(null);
      return false;
    }
  }

  function signOut() { writeSession(null); }

  window.UrbanovaApi = {
    baseUrl,
    ApiError,
    get session() { return session; },
    get isSignedIn() { return session !== null; },
    /** Subscribe to session changes; returns an unsubscribe function. */
    onSessionChange(fn) { listeners.add(fn); return () => listeners.delete(fn); },
    /** Generic authenticated GET/POST helper for future pages (keeps error handling identical). */
    request: (path, options) => send(path, options).then(r => r.payload),
    register,
    login,
    me,
    refresh,
    signOut,
  };
})();
