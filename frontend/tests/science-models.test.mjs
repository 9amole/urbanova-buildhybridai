import { test } from 'node:test';
import assert from 'node:assert/strict';
import { dashboardModel,defaultScenario,selectedValue,completedRun } from '../src/dashboard/scienceModels.js';

test('a successful trend-only site run exposes its regional and plot results even without surface heat',()=>{
  const data={mode:'site',state:'site',tiles:{site:[{name:'surface_heat',state:'unavailable',reason:'Not selected'}]},existing:{trends:[{id:'t2m_max',rate:'+0.34 °C per decade'}],site_trends:[{id:'lst',rate:'+1.74 °C per decade'}]},activity:[{id:'run_saved',status:'succeeded'}]};
  const view=dashboardModel(data);
  assert.equal(view.regionalTrends[0].rate,'+0.34 °C per decade');
  assert.equal(view.siteTrends[0].rate,'+1.74 °C per decade');
  assert.equal(view.metrics[0].state,'unavailable');
  assert.equal(view.activity[0].id,'run_saved');
});
test('design dashboard reads the API nested design table and keeps genuine zero values',()=>{
  const view=dashboardModel({mode:'design',tiles:{metrics:[{name:'shade',state:'available',value:0}]},designs:{designs:[{scenario_id:'base',indicators:{shade:{value:0}}}],directions:{shade:'higher'}}});
  assert.equal(view.designs[0].scenario_id,'base');
  assert.equal(selectedValue(view.metrics[0]),0);
  assert.equal(selectedValue({state:'unavailable',value:0}),null);
  assert.equal(selectedValue(null),null);
});
test('baseline is the default design, superseded snapshots and drafts do not replace it',()=>{
  assert.equal(defaultScenario([{id:'old',kind:'baseline',status:'superseded'},{id:'draft',kind:'alternative',status:'draft'},{id:'base',kind:'baseline',status:'active'}]),'base');
  assert.equal(defaultScenario([]),'');
  assert.equal(completedRun([{id:'pending',status:'running'},{id:'partial',status:'partially_succeeded'}]).id,'partial');
});
