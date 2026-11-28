import { test } from 'node:test';
import assert from 'node:assert/strict';
import { boundaryLocation, singleCoordinate } from '../src/dashboard/siteLocation.js';

const boundary={type:'Polygon',coordinates:[[[31.8489726,30.1190886],[31.8510483,30.1191068],[31.8510274,30.1209113],[31.8489517,30.1208932],[31.8489726,30.1190886]]]};
test('the supplied boundary contains the intended sample pin and supplies a separate latitude/longitude',()=>{
  const result=boundaryLocation(boundary,'30.1200','31.8500');
  assert.equal(result.distanceM,0);assert.equal(result.blocked,false);
  assert.ok(Math.abs(result.latitude-30.12)<0.00001);
  assert.ok(Math.abs(result.longitude-31.85)<0.00001);
});
test('detects the actual saved concatenated numbers without rewriting them',()=>{
  const latitude='31.848972630119089',longitude='31.851027430120912';
  const result=boundaryLocation(boundary,latitude,longitude);
  assert.equal(result.blocked,true);assert.ok(result.distanceM>191000 && result.distanceM<193000);
  assert.equal(latitude,'31.848972630119089');assert.equal(longitude,'31.851027430120912');
});
test('pasting a GeoJSON pair into a single coordinate field is rejected',()=>{
  for(const text of ['31.8489726,30.1190886','[31.85,30.12]','31.85 30.12','31.85;30.12'])
    assert.throws(()=>singleCoordinate(text,'Latitude'),/one decimal number/);
  assert.equal(singleCoordinate(' 30.1200\n','Latitude'),30.12);
  assert.equal(singleCoordinate('-55.4','Longitude'),-55.4);
  assert.throws(()=>singleCoordinate('91','Latitude'),/between/);
});
test('an intentionally chosen replacement pin lies inside a polygon with a hole',()=>{
  const polygon={type:'Polygon',coordinates:[[[0,0],[4,0],[4,4],[0,4],[0,0]],[[1,1],[3,1],[3,3],[1,3],[1,1]]]};
  const result=boundaryLocation(polygon,'2','2');
  assert.ok(result.distanceM>100000);
  assert.equal(boundaryLocation(polygon,String(result.latitude),String(result.longitude)).distanceM,0);
});
test('handles concave and multi-part boundaries and the antimeridian',()=>{
  const concave={type:'Polygon',coordinates:[[[0,0],[3,0],[3,1],[1,1],[1,3],[0,3],[0,0]]]};
  const suggested=boundaryLocation(concave,'','');
  assert.equal(boundaryLocation(concave,suggested.latitude,suggested.longitude).distanceM,0);
  const parts={type:'MultiPolygon',coordinates:[boundary.coordinates,[[[32,31],[32.01,31],[32.01,31.01],[32,31.01],[32,31]]]]};
  assert.equal(boundaryLocation(parts,'30.12','31.85').distanceM,0);
  const dateline={type:'Polygon',coordinates:[[[179.9,10],[-179.9,10],[-179.9,10.2],[179.9,10.2],[179.9,10]]]};
  assert.equal(boundaryLocation(dateline,'10.1','180').distanceM,0);
});
