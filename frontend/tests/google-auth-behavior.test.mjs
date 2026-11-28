// F-01 + F-13: BEHAVIORAL harness (no large DOM framework; minimal deterministic stubs).
// Existing source-string guards in google-auth.test.mjs remain; these prove runtime behavior.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  initGoogleIdentity,
  loadGoogleIdentityScript,
  resetGoogleIdentityForTests,
} from '../src/auth/googleIdentity.js';
import { createGoogleCredentialHandler } from '../src/auth/googleCredentialHandler.js';

const GSI_SRC = 'https://accounts.google.com/gsi/client';

// --- minimal deterministic DOM stub for googleIdentity.js ---
function makeDom() {
  const created = [];
  const listenersKey = Symbol('listeners');
  class StubScript {
    constructor(tag) {
      this.tagName = String(tag).toUpperCase();
      this.dataset = {};
      this.async = false;
      this.defer = false;
      this.parentNode = null;
      this.removed = false;
      this.onload = null;
      this.onerror = null;
      this[listenersKey] = {};
      this._src = '';
    }
    set src(v) { this._src = String(v); }
    get src() { return this._src; }
    addEventListener(type, fn) { (this[listenersKey][type] ??= []).push(fn); }
    removeEventListener(type, fn) { const a = this[listenersKey][type]; if (a) { const i = a.indexOf(fn); if (i >= 0) a.splice(i, 1); } }
    remove() {
      this.removed = true;
      if (this.parentNode) { const i = this.parentNode.children.indexOf(this); if (i >= 0) this.parentNode.children.splice(i, 1); this.parentNode = null; }
    }
    fire(type) {
      const list = (this[listenersKey][type] || []).slice();
      for (const fn of list) fn({});
      if (type === 'load' && this.onload) this.onload({});
      if (type === 'error' && this.onerror) this.onerror({});
    }
  }
  const head = { children: [], appendChild(node) { node.parentNode = this; this.children.push(node); created.push(node); return node; } };
  const document = {
    head,
    createElement: (tag) => new StubScript(tag),
    querySelector(sel) {
      const m = /^script\[src="(.*)"\]$/.exec(sel);
      if (!m) return null;
      return head.children.find((n) => n.tagName === 'SCRIPT' && n.src === m[1] && !n.removed) || null;
    },
  };
  const window = { google: undefined };
  return { document, window, created, activeScripts: () => head.children.filter((n) => !n.removed) };
}

// ---- F-01 (1): exactly one Google GIS script node appended across concurrent calls ----
test('behavioral: concurrent loadGoogleIdentityScript appends exactly one Google GIS script node', async () => {
  resetGoogleIdentityForTests();
  const dom = makeDom();
  const p1 = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  const p2 = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  const p3 = loadGoogleIdentityScript({ document: dom.document, window: dom.window });

  assert.equal(dom.created.length, 1, 'exactly one script appended across concurrent calls');
  assert.equal(dom.created[0].src, GSI_SRC);
  assert.equal(dom.created[0].async, true);
  assert.equal(dom.created[0].defer, true);

  dom.window.google = { accounts: { id: {} } };
  dom.created[0].fire('load');
  const results = await Promise.all([p1, p2, p3]);
  assert.equal(dom.created.length, 1, 'still exactly one node after resolution');
  assert.ok(results.every((r) => r === dom.window.google));
  resetGoogleIdentityForTests();
});

// ---- F-01 (2): successful loading resolves every waiter without duplicate callbacks ----
test('behavioral: successful loading resolves every waiter exactly once; no duplicate append', async () => {
  resetGoogleIdentityForTests();
  const dom = makeDom();
  let resolutions = 0;
  const track = (p) => p.then((v) => { resolutions++; return v; });
  const p1 = track(loadGoogleIdentityScript({ document: dom.document, window: dom.window }));
  const p2 = track(loadGoogleIdentityScript({ document: dom.document, window: dom.window }));

  dom.window.google = { accounts: { id: {} } };
  dom.created[0].fire('load');
  await Promise.all([p1, p2]);

  assert.equal(resolutions, 2, 'every waiter resolved');
  assert.equal(dom.created.length, 1, 'no duplicate script node');
  dom.created[0].fire('load'); // firing again does not double-resolve or append
  await Promise.resolve();
  assert.equal(resolutions, 2);
  assert.equal(dom.created.length, 1);
  resetGoogleIdentityForTests();
});

// ---- F-01 (3): failed script loading clears the cached promise ----
test('behavioral: failed script loading clears the cached promise', async () => {
  resetGoogleIdentityForTests();
  const dom = makeDom();
  const p1 = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  const rejected = p1.catch((e) => e);
  dom.created[0].fire('error'); // failed load
  const err = await rejected;
  assert.ok(err instanceof Error);
  assert.doesNotMatch(String(err.message), /accounts\.google|gsi\/client/); // safe message, no URL/token

  // cached promise cleared: a subsequent call starts a FRESH attempt (not the same rejected promise)
  const p2 = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  assert.notEqual(p2, p1);
  dom.window.google = { accounts: { id: {} } };
  dom.activeScripts().forEach((s) => s.fire('load'));
  await p2;
  resetGoogleIdentityForTests();
});

// ---- F-01 (4): retry after failure creates ONE replacement live script, not duplicate active scripts ----
test('behavioral: retry after failure creates one replacement live script, not duplicates', async () => {
  resetGoogleIdentityForTests();
  const dom = makeDom();

  const first = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  const firstSettled = first.catch(() => 'failed');
  const failedNode = dom.created[0];
  failedNode.fire('error');
  assert.equal(await firstSettled, 'failed');

  const retry = loadGoogleIdentityScript({ document: dom.document, window: dom.window });
  const replacement = dom.activeScripts().filter((s) => s.src === GSI_SRC);
  assert.equal(replacement.length, 1, 'exactly one replacement live script');
  assert.notEqual(replacement[0], failedNode, 'failed node replaced');
  assert.equal(failedNode.removed, true, 'broken node removed');
  assert.equal(dom.activeScripts().filter((s) => s.src === GSI_SRC).length, 1);

  dom.window.google = { accounts: { id: {} } };
  replacement[0].fire('load');
  await retry;
  assert.equal(dom.activeScripts().filter((s) => s.src === GSI_SRC).length, 1);
  resetGoogleIdentityForTests();
});

// ---- F-01 (5): initialization occurs once per client ID ----
test('behavioral: GIS initialization occurs once per client ID', () => {
  resetGoogleIdentityForTests();
  let initCalls = 0; let registered = null;
  const google = { accounts: { id: { initialize(cfg) { initCalls++; registered = cfg; } } } };
  initGoogleIdentity(google, 'cid-1', { onCredential() {}, onError() {} });
  initGoogleIdentity(google, 'cid-1', { onCredential() {}, onError() {} });
  initGoogleIdentity(google, 'cid-1', { onCredential() {}, onError() {} });
  assert.equal(initCalls, 1, 'initialized once per client ID');
  assert.equal(registered.client_id, 'cid-1');
  assert.ok(!('auto_select' in registered));
  initGoogleIdentity(google, 'cid-2', { onCredential() {}, onError() {} }); // different ID re-initializes once
  assert.equal(initCalls, 2);
  resetGoogleIdentityForTests();
});

// ---- F-01 (6): latest credential callback is invoked exactly once ----
test('behavioral: latest credential callback invoked exactly once', () => {
  resetGoogleIdentityForTests();
  let registered = null;
  const google = { accounts: { id: { initialize(cfg) { registered = cfg; } } } };
  const calls = [];
  initGoogleIdentity(google, 'cid', { onCredential: (t) => calls.push(`first:${t}`), onError() {} });
  initGoogleIdentity(google, 'cid', { onCredential: (t) => calls.push(`latest:${t}`), onError() {} });

  registered.callback({ credential: 'SECRET-TOKEN-VALUE' }); // GIS fires once
  assert.deepEqual(calls, ['latest:SECRET-TOKEN-VALUE'], 'only latest handler, exactly once');
  assert.ok(!calls.some((c) => c.startsWith('first:')), 'stale handler not invoked');
  resetGoogleIdentityForTests();
});

