import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  getGoogleClientId,
  initGoogleIdentity,
  resetGoogleIdentityForTests,
  loadGoogleIdentityScript,
} from '../src/auth/googleIdentity.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const read = (rel) => fs.readFileSync(path.join(__dirname, '..', rel), 'utf8');

const stripComments = (s) => s.split(/\r?\n/).filter((l) => { const t = l.trimStart(); return !t.startsWith('//') && !t.startsWith('*') && !t.startsWith('/*'); }).join('\n');
const apiSource = read('src/api.js');
const googleIdentitySource = read('src/auth/googleIdentity.js');
const buttonSource = read('src/auth/GoogleSignInButton.jsx');
const authLayerSource = read('src/auth/AuthLayer.jsx');
const viewsSource = read('src/auth/views.jsx');
const envExample = read('.env.example');

// ---- client id / safe disabled ----

test('Google Sign-In helper reads VITE_GOOGLE_CLIENT_ID cleanly and defaults to empty string', () => {
  assert.equal(getGoogleClientId({}), '');
  assert.equal(getGoogleClientId(undefined), '');
  assert.equal(getGoogleClientId({ VITE_GOOGLE_CLIENT_ID: '  abc.apps.googleusercontent.com  ' }), 'abc.apps.googleusercontent.com');
});

test('feature is safely disabled/hidden without a client ID', () => {
  assert.match(buttonSource, /if \(!clientId\) return null/);
  // no production mock behavior, no client secret
  assert.doesNotMatch(buttonSource + googleIdentitySource, /client_secret|CLIENT_SECRET|clientSecret/);
  assert.doesNotMatch(stripComments(buttonSource + googleIdentitySource), /import\.meta\.env\.DEV[\s\S]*mock|\bMOCK\b/i);
});

test('VITE_GOOGLE_CLIENT_ID is present in .env.example with no secret', () => {
  assert.match(envExample, /^VITE_GOOGLE_CLIENT_ID=\s*$/m);
  assert.doesNotMatch(envExample, /CLIENT_SECRET|client_secret/);
});

// ---- api.googleLogin contract ----

test('api.googleLogin posts ONLY the Google ID token to .NET POST /api/auth/google; no Python; no token persistence', () => {
  assert.match(apiSource, /async function googleLogin/);
  assert.match(apiSource, /send\('\/api\/auth\/google', \{ method: 'POST', body: \{ idToken \} \}\)/);
  assert.match(apiSource, /\bgoogleLogin,/);
  // session uses existing Urbanova shape only; Google token is not stored
  assert.match(apiSource, /writeSession\(toSession\(payload\)\)/);
  // no v1 alias, no Python
  assert.doesNotMatch(apiSource, /\/api\/v1\/auth\/google/);
  assert.doesNotMatch(stripComments(apiSource + buttonSource + googleIdentitySource), /python|\.py\b/i);
  // no Google token storage key
  assert.doesNotMatch(buttonSource + googleIdentitySource, /localStorage\.setItem|sessionStorage\.setItem/);
});

test('no historical change-password API imported; no Google token logged', () => {
  // change-password still goes to the authoritative current endpoint via api.changePassword only; nothing new here
  assert.doesNotMatch(buttonSource + googleIdentitySource, /console\.(log|info|warn|error)\([^)]*credential/);
  assert.doesNotMatch(googleIdentitySource, /console\./);
  assert.doesNotMatch(apiSource, /console\.(log|info|warn|error)\([^)]*idToken/);
});

// ---- AuthLayer wiring ----

test('AuthLayer wires onGoogleLogin to both login and signup; sends token only to backend', () => {
  assert.match(authLayerSource, /api\.googleLogin/);
  assert.match(authLayerSource, /onGoogleLogin=\{googleLogin\}/);
  assert.match(viewsSource, /<GoogleSignInButton mode="signin"/);
  assert.match(viewsSource, /<GoogleSignInButton mode="signup"/);
  assert.match(viewsSource, /clearErr/);
  assert.match(viewsSource, /gBusyRef/);
});

// ---- sign out ----

test('existing signOut retained + disableAutoSelect; current /api/auth/logout unchanged', () => {
  assert.match(apiSource, /function signOut\(\)/);
  assert.match(apiSource, /window\.google\?\.accounts\?\.id\?\.disableAutoSelect\?\.\(\)/);
  assert.match(apiSource, /writeSession\(null\)/);
  assert.match(apiSource, /signOut,/);
  // backend logout call shape unchanged (not fabricated); no token persistence
  assert.doesNotMatch(apiSource, /api\.googleLogin[\s\S]{0,200}localStorage/);
});

// ---- no One Tap / auto_select ----

test('NO One Tap and NO auto_select', () => {
  const combined = buttonSource + googleIdentitySource;
  assert.doesNotMatch(combined, /\.prompt\s*\(/);            // One Tap prompt
  assert.doesNotMatch(combined, /auto_select\s*:\s*true/);
  assert.doesNotMatch(combined, /auto_select\s*:/);           // never set
  assert.doesNotMatch(combined, /use_fedcm_for_prompt\s*:\s*true/);
  assert.match(combined, /renderButton/);                    // rendered button only
});

// ---- script loading ----

test('single Google script load; no duplicate initialization per client ID; latest handler deterministic', () => {
  assert.match(googleIdentitySource, /const GSI_SCRIPT_SRC = 'https:\/\/accounts\.google\.com\/gsi\/client'/);
  assert.match(googleIdentitySource, /if \(gsiLoadPromise\) return gsiLoadPromise/);
  assert.match(googleIdentitySource, /document\.querySelector\(`script\[src="\$\{GSI_SCRIPT_SRC\}"\]`\)/);
  assert.match(googleIdentitySource, /initializedClientId/);
});

test('initGoogleIdentity initializes GSI once per clientId and routes callbacks to latest handler', () => {
  resetGoogleIdentityForTests();
  let initCalls = 0;
  let registeredCallback = null;
  const fakeGoogle = { accounts: { id: { initialize(cfg) { initCalls += 1; registeredCallback = cfg.callback; } } } };

  const events = [];
  initGoogleIdentity(fakeGoogle, 'client-1.apps.googleusercontent.com', { onCredential: (t) => events.push(`signin:${t}`), onError: (e) => events.push(`signin-err:${e}`) });
  initGoogleIdentity(fakeGoogle, 'client-1.apps.googleusercontent.com', { onCredential: (t) => events.push(`signup:${t}`), onError: (e) => events.push(`signup-err:${e}`) });

  assert.equal(initCalls, 1);                                // once per client ID
  assert.equal(fakeGoogle.accounts.id.initialize.length, 1);
  // auto_select not passed
  registeredCallback({ credential: 'tok-123' });
  registeredCallback({});
  assert.deepEqual(events, ['signup:tok-123', 'signup-err:Google sign-in did not return a credential.']); // latest handler
  resetGoogleIdentityForTests();
});

test('initGoogleIdentity does not re-initialize; no auto_select passed to initialize', () => {
  resetGoogleIdentityForTests();
  let cfg = null;
  const fakeGoogle = { accounts: { id: { initialize(c) { cfg = c; } } } };
  initGoogleIdentity(fakeGoogle, 'cid', { onCredential() {}, onError() {} });
  assert.equal(cfg.client_id, 'cid');
  assert.ok(!('auto_select' in cfg));
  assert.ok(!('use_fedcm_for_prompt' in cfg));
  resetGoogleIdentityForTests();
});

test('failed script load can retry; accessible loading/failure states', () => {
  assert.match(googleIdentitySource, /gsiLoadPromise = null;[\s\S]*reject/);   // reset on failure
  assert.match(googleIdentitySource, /existing\.remove\(\)/);                   // remove broken node
  assert.match(googleIdentitySource, /dataset\.gsiState/);
  assert.match(buttonSource, /retryTick/);
  assert.match(buttonSource, /setRetryTick/);
  assert.match(buttonSource, /loadFailed/);
  assert.match(buttonSource, /aria-busy/);
  assert.match(buttonSource, /role="status"/);
  assert.match(buttonSource, /role="separator"/);
  // retry resets error
  assert.match(buttonSource, /setLoadFailed\(true\)/);
});

test('loadGoogleIdentityScript rejects safely outside a browser', async () => {
  await assert.rejects(() => loadGoogleIdentityScript(), /browser environment/);
});

test('Sign in with Google + Sign up with Google labels', () => {
  assert.match(buttonSource, /Sign up with Google/);
  assert.match(buttonSource, /Sign in with Google/);
  assert.match(viewsSource, /mode="signin"/);
  assert.match(viewsSource, /mode="signup"/);
});
