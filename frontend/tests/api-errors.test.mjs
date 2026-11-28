import { test } from 'node:test';
import assert from 'node:assert/strict';
import { errorText, normalizeApiProblem } from '../src/apiErrors.js';

test('FastAPI missing upload fields produce named messages rather than object strings',()=>{
  const result=normalizeApiProblem({detail:[{type:'missing',loc:['body','file'],msg:'Field required',input:null},{type:'missing',loc:['body','category'],msg:'Field required',input:null}]});
  assert.equal(result.detail,'file: Field required; category: Field required');
  assert.deepEqual(result.fieldErrors,{file:['Field required'],category:['Field required']});
});
test('handles .NET validation, simple details and provider errors without exposing inputs',()=>{
  assert.equal(normalizeApiProblem({errors:{Name:['Enter a name.']}}).detail,'Name: Enter a name.');
  assert.equal(normalizeApiProblem({detail:'Only GeoJSON can be imported.'}).detail,'Only GeoJSON can be imported.');
  assert.equal(normalizeApiProblem({detail:{message:'Source unavailable',input:'private content'}}).detail,'Source unavailable');
  assert.equal(normalizeApiProblem({detail:[{loc:['body','file'],msg:'Invalid file',input:'private content'}]}).detail,'file: Invalid file');
  assert.equal(errorText([{message:'Check CRS'},{message:'Review units'}]),'Check CRS; Review units');
  assert.equal(errorText({input:'private content'}),'');
});
