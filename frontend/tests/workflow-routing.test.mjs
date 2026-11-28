import { test } from 'node:test';
import assert from 'node:assert/strict';
import { parseRoute } from '../src/router.js';
test('selected analysis run survives results and report links and browser reloads',()=>{
  for(const tab of ['results','report','trends']){
    const route=parseRoute(`#/dashboard/6cb1c745-9baf-4c77-93f1-e216d1ee1e9d/${tab}?run=run_selected`);
    assert.equal(route.projectId,'6cb1c745-9baf-4c77-93f1-e216d1ee1e9d');
    assert.equal(route.tab,tab);assert.equal(route.runId,'run_selected');
  }
  assert.equal(parseRoute('#/dashboard/project/setup').runId,null);
});
