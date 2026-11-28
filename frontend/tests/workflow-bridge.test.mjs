import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import { test } from 'node:test';
import assert from 'node:assert/strict';

const source = readFileSync(new URL('../../backend/src/Urbanova.Api/Workflow/embedded.js', import.meta.url), 'utf8');
function bridge() {
  const listeners = new Map();
  const requests = [];
  const parent = { postMessage(message, origin) { requests.push({ message, origin }); } };
  const window = { parent, addEventListener(type, fn) { listeners.set(type, fn); } };
  const location = { search: '?embedded=1&parentOrigin=https%3A%2F%2Ffrontend.example', hash: '#/projects' };
  const context = vm.createContext({ window, location, URLSearchParams, Map, Promise, Error, FormData, Response, setTimeout, clearTimeout });
  vm.runInContext(source, context);
  return { requests, parent, location,
    call: (path, options) => context.workflowRequest(path, options),
    receive: (data, origin = 'https://frontend.example', sender = parent) => listeners.get('message')({ data, origin, source: sender }),
    hashchange: () => listeners.get('hashchange')() };
}

test('returns real response data and ignores replies from another origin or window', async () => {
  const b = bridge();
  const pending = b.call('/projects', {});
  const { message, origin } = b.requests[0];
  assert.equal(origin, 'https://frontend.example');
  const reply = { type: 'urbanova:response', id: message.id, result: { payload: [{ id: 'saved-project' }] } };
  b.receive({ ...reply, result: { payload: 'forged' } }, 'https://attacker.example');
  b.receive({ ...reply, result: { payload: 'forged' } }, origin, {});
  b.receive(reply);
  assert.deepEqual(await pending, [{ id: 'saved-project' }]);
});

test('retains upload files and binary report downloads', async () => {
  const b = bridge();
  const form = new FormData();
  form.append('category', 'urban_plan');
  form.append('file', new Blob(['{"type":"FeatureCollection","features":[]}']), 'design.geojson');
  const pending = b.call('/projects/site/uploads', { body: form });
  const request = b.requests[0].message;
  assert.equal(request.options.method, 'POST');
  assert.equal(request.options.form[1][1].name, 'design.geojson');
  assert.match(await request.options.form[1][1].text(), /FeatureCollection/);
  b.receive({ type: 'urbanova:response', id: request.id, result: { payload: { id: 'file' } } });
  assert.equal((await pending).id, 'file');
  const download = b.call('/reports/id/pdf', { raw: true });
  const bytes = new Uint8Array([37, 80, 68, 70, 0, 255]);
  b.receive({ type: 'urbanova:response', id: b.requests[1].message.id,
    result: { status: 200, payload: new Blob([bytes]), headers: { 'content-type': 'application/pdf' } } });
  const response = await download;
  assert.equal(response.headers.get('content-type'), 'application/pdf');
  assert.deepEqual(new Uint8Array(await response.arrayBuffer()), bytes);
});

test('service errors reject the action and route updates accept only internal paths', async () => {
  const b = bridge();
  const pending = b.call('/projects/site/confirm-location', { method: 'POST' });
  b.receive({ type: 'urbanova:response', id: b.requests[0].message.id,
    error: { message: 'The location is outside the site.', status: 422 } });
  await assert.rejects(pending, /outside the site/);
  b.receive({ type: 'urbanova:route', hash: 'https://attacker.example' });
  assert.equal(b.location.hash, '#/projects');
  b.receive({ type: 'urbanova:route', hash: '#/p/project/results/run' });
  assert.equal(b.location.hash, '#/p/project/results/run');
  b.hashchange();
  assert.equal(b.requests[1].message.type, 'urbanova:navigate');
});
