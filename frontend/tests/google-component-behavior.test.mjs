// F-01 (7/8) + F-13 component-level + api-credential behavioral tests.
// Uses Vite's ssrLoadModule to load .jsx + extensionless imports WITHOUT a large DOM framework;
// a tiny test-only renderer (react-test-renderer) + minimal DOM stub. No production browser deps.
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'vite';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(__dirname, '..');
const GSI_SRC = 'https://accounts.google.com/gsi/client';

let server;
before(async () => {
  globalThis.IS_REACT_ACT_ENVIRONMENT = true;
  server = await createServer({ root, logLevel: 'silent', server: { middlewareMode: true }, appType: 'custom' });
});
after(async () => { await server?.close(); });

function makeDom() {
  const created = [];
  const listenersKey = Symbol('listeners');
  class StubScript {
    constructor(tag) {
      this.tagName = String(tag).toUpperCase();
      this.dataset = {}; this.async = false; this.defer = false; this.parentNode = null;
      this.removed = false; this.onload = null; this.onerror = null; this[listenersKey] = {}; this._src = '';
    }
    set src(v) { this._src = String(v); }
    get src() { return this._src; }
    addEventListener(type, fn) { (this[listenersKey][type] ??= []).push(fn); }
    removeEventListener(type, fn) { const a = this[listenersKey][type]; if (a) { const i = a.indexOf(fn); if (i >= 0) a.splice(i, 1); } }
    remove() { this.removed = true; if (this.parentNode) { const i = this.parentNode.children.indexOf(this); if (i >= 0) this.parentNode.children.splice(i, 1); this.parentNode = null; } }
    fire(type) { const l = (this[listenersKey][type] || []).slice(); for (const fn of l) fn({}); if (type === 'load' && this.onload) this.onload({}); if (type === 'error' && this.onerror) this.onerror({}); }
  }
  const head = { children: [], appendChild(n) { n.parentNode = this; this.children.push(n); created.push(n); return n; } };
  const document = { head, createElement: (t) => new StubScript(t), querySelector(sel) { const m = /^script\[src="(.*)"\]$/.exec(sel); return m ? head.children.find((n) => n.tagName === 'SCRIPT' && n.src === m[1] && !n.removed) || null : null; } };
  const window = { google: undefined };
  return { document, window, created };
}

// ---- F-01 (7): Google credential sent to api.googleLogin; never storage/URL/console ----
test('behavioral: Google credential goes only to api.googleLogin; never localStorage/sessionStorage/URL/console', async () => {
  const FAKE_CREDENTIAL = 'fake-google-credential-XYZ';
  const storageOps = [];
  const mkStorage = (name) => ({ _m: {}, getItem(k) { return this._m[k] ?? null; }, setItem(k, v) { storageOps.push([name, 'setItem', String(k), String(v)]); this._m[k] = String(v); }, removeItem(k) { storageOps.push([name, 'removeItem', String(k)]); delete this._m[k]; }, clear() { this._m = {}; } });
  const urlBefore = 'http://localhost/auth';
  const historyCalls = []; const consoleCalls = []; const fetchCalls = [];

  globalThis.window = { URBANOVA_CONFIG: { apiBaseUrl: '' }, google: undefined, location: { href: urlBefore } };
  globalThis.localStorage = mkStorage('localStorage'); globalThis.sessionStorage = mkStorage('sessionStorage');
  globalThis.location = { origin: 'http://localhost', protocol: 'http:', hostname: 'localhost', port: '', pathname: '/auth', search: '', hash: '', href: urlBefore };
  globalThis.history = { replaceState: (...a) => historyCalls.push(a), pushState: (...a) => historyCalls.push(a) };
  const realConsole = { log: console.log, info: console.info, warn: console.warn, error: console.error };
  console.log = (...a) => consoleCalls.push(['log', a.join(' ')]);
  console.info = (...a) => consoleCalls.push(['info', a.join(' ')]);
  console.warn = (...a) => consoleCalls.push(['warn', a.join(' ')]);
  console.error = (...a) => consoleCalls.push(['error', a.join(' ')]);
  globalThis.fetch = async (url, opts) => { fetchCalls.push([String(url), opts]); return { status: 200, ok: true, headers: { get: (h) => (h.toLowerCase() === 'content-type' ? 'application/json' : null), entries: () => [].values() }, text: async () => JSON.stringify({ accessToken: 'fake-ub-access', refreshToken: 'fake-ub-refresh', expiresAtUtc: '2099-01-01T00:00:00Z', userId: 'u1', email: 'a@example.com', displayName: 'A' }) }; };

  try {
    const { api } = await server.ssrLoadModule('/src/api.js');
    await api.googleLogin({ idToken: FAKE_CREDENTIAL, remember: true });
  } finally {
    console.log = realConsole.log; console.info = realConsole.info; console.warn = realConsole.warn; console.error = realConsole.error;
  }

  const googleCalls = fetchCalls.filter(([u]) => String(u).includes('/api/auth/google'));
  assert.equal(googleCalls.length, 1, 'sent to api.googleLogin -> POST .NET /api/auth/google');
  assert.ok(!fetchCalls.some(([u]) => /python|\.py|\/api\/v1\/auth\/google/.test(String(u))));
  assert.deepEqual(JSON.parse(googleCalls[0][1].body), { idToken: FAKE_CREDENTIAL });
  assert.ok(!JSON.stringify(storageOps).includes(FAKE_CREDENTIAL), 'credential never written to localStorage/sessionStorage');
  assert.ok(!JSON.stringify(historyCalls).includes(FAKE_CREDENTIAL), 'credential never put in URL/history');
  assert.ok(!JSON.stringify(consoleCalls).includes(FAKE_CREDENTIAL), 'credential never logged to console');
  assert.equal(globalThis.location.href, urlBefore, 'URL unchanged');
  for (const op of storageOps.filter((o) => o[1] === 'setItem')) { assert.ok(!String(op[3]).includes(FAKE_CREDENTIAL)); assert.ok(!String(op[2]).includes(FAKE_CREDENTIAL)); }
});

// ---- F-01 (8) + F-13: component cleanup; no stale handlers after unmount ----
test('behavioral: GoogleSignInButton cleanup does not invoke stale handlers after unmount', async () => {
  const React = (await import('react')).default;
  const { act, create } = await import('react-test-renderer');
  const { default: GoogleSignInButton } = await server.ssrLoadModule('/src/auth/GoogleSignInButton.jsx');
  const { resetGoogleIdentityForTests } = await server.ssrLoadModule('/src/auth/googleIdentity.js');

  const rafQueue = [];
  globalThis.requestAnimationFrame = (fn) => { rafQueue.push(fn); return rafQueue.length; };
  globalThis.cancelAnimationFrame = (id) => { if (id) rafQueue[id - 1] = null; };
  const dom = makeDom();
  let registered = null;
  dom.window.google = { accounts: { id: { initialize(cfg) { registered = cfg; }, renderButton() {}, disableAutoSelect() {} } } };
  globalThis.document = dom.document; globalThis.window = dom.window;

  let onCredentialCalls = 0; let onErrorCalls = 0;
  let root;
  await act(async () => { root = create(React.createElement(GoogleSignInButton, { clientId: 'cid-test', onCredential: () => { onCredentialCalls++; }, onError: () => { onErrorCalls++; } })); });
  await act(async () => { const q = rafQueue.splice(0); for (const fn of q) if (fn) fn(); });

  assert.ok(registered, 'GIS callback registered while mounted');
  await act(async () => { registered.callback({ credential: 'LIVE-TOKEN' }); });
  assert.equal(onCredentialCalls, 1);

  await act(async () => { root.unmount(); }); // cleanup cancels
  registered.callback({ credential: 'STALE-TOKEN' });
  registered.callback({});
  await act(async () => { const q = rafQueue.splice(0); for (const fn of q) if (fn) fn(); });
  await Promise.resolve();

  assert.equal(onCredentialCalls, 1, 'no stale credential callback affects an unmounted view');
  assert.equal(onErrorCalls, 0, 'no error invoked after unmount');
  resetGoogleIdentityForTests();
});
