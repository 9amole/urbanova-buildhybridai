// Local preview only. The scientific service remains authoritative for geodesic validation.
const RADIANS = Math.PI / 180;
const METRES_PER_DEGREE = 6371008.8 * RADIANS;
const longitudeDelta = (value, origin) => ((value - origin + 540) % 360) - 180;

export function singleCoordinate(text, axis) {
  const value = String(text).trim();
  if (typeof text !== 'number' && !/^[+-]?(?:\d+(?:\.\d*)?|\.\d+)$/.test(value))
    throw new Error(`Enter one decimal number in ${axis}. GeoJSON pairs use [longitude, latitude]; put each number in its own field.`);
  const number = Number(value), limit = axis === 'Latitude' ? 90 : 180;
  if (!Number.isFinite(number) || Math.abs(number) > limit)
    throw new Error(`${axis} must be between ${-limit} and ${limit}.`);
  return number;
}

function ringsOf(boundary) {
  const polygons = boundary?.type === 'Polygon' ? [boundary.coordinates] : boundary?.type === 'MultiPolygon' ? boundary.coordinates : [];
  if (!polygons.length || polygons.some(p => !p.length || p.some(r => !Array.isArray(r) || r.length < 4 || r.some(v =>
    !Array.isArray(v) || !Number.isFinite(v[0]) || !Number.isFinite(v[1]) || Math.abs(v[0]) > 180 || Math.abs(v[1]) > 90))))
    throw new Error('The boundary must contain valid WGS 84 polygon rings with [longitude, latitude] vertices.');
  return polygons;
}

function segmentDistance(point, a, b) {
  const dx=b[0]-a[0],dy=b[1]-a[1],length=dx*dx+dy*dy;
  const t=length ? Math.max(0,Math.min(1,((point[0]-a[0])*dx+(point[1]-a[1])*dy)/length)) : 0;
  return Math.hypot(point[0]-a[0]-t*dx,point[1]-a[1]-t*dy);
}
function inRing(point, ring) {
  let inside=false;
  for(let i=0,j=ring.length-1;i<ring.length;j=i++) {
    if(segmentDistance(point,ring[j],ring[i])<1e-10)return true;
    const [x,y]=ring[i],[xj,yj]=ring[j];
    if((y>point[1])!==(yj>point[1]) && point[0]<(xj-x)*(point[1]-y)/(yj-y)+x)inside=!inside;
  }
  return inside;
}
const inPolygon=(point,rings)=>inRing(point,rings[0])&&!rings.slice(1).some(r=>inRing(point,r));

export function boundaryLocation(boundary, latitude, longitude) {
  const polygons=ringsOf(boundary);
  const origin=polygons[0][0][0][0];
  const local=polygons.map(p=>p.map(r=>r.map(([x,y])=>[origin+longitudeDelta(x,origin),y])));
  const area=ring=>Math.abs(ring.reduce((n,p,i)=>{const q=ring[(i+1)%ring.length];return n+p[0]*q[1]-q[0]*p[1];},0))/2;
  const largest=local.reduce((best,p)=>area(p[0])>area(best[0])?p:best,local[0]);
  const outer=largest[0];
  let signedArea=0,cx=0,cy=0;
  // Subtract an anchor before the area sum to avoid cancellation for small plots.
  const [ax,ay]=outer[0];
  for(let i=0;i<outer.length-1;i++) {
    const [x,y]=[outer[i][0]-ax,outer[i][1]-ay], [nx,ny]=[outer[i+1][0]-ax,outer[i+1][1]-ay];
    const cross=x*ny-nx*y;signedArea+=cross;cx+=(x+nx)*cross;cy+=(y+ny)*cross;
  }
  let suggested=signedArea ? [ax+cx/(3*signedArea),ay+cy/(3*signedArea)] : outer[0];
  if(!inPolygon(suggested,largest)) {
    // Scan a horizontal slice to choose a point inside a concave plot or around a hole.
    const ys=[...new Set(largest.flatMap(r=>r.map(p=>p[1])))].sort((a,b)=>a-b);
    const levels=ys.slice(1).map((y,i)=>(ys[i]+y)/2);
    let widest=0,point=outer[0];
    for(const y of levels) {
      const crossings=[];
      for(const ring of largest)for(let i=1;i<ring.length;i++) {
        const [a,b]=[ring[i-1],ring[i]];
        if((a[1]>y)!==(b[1]>y))crossings.push(a[0]+(y-a[1])*(b[0]-a[0])/(b[1]-a[1]));
      }
      crossings.sort((a,b)=>a-b);
      for(let i=1;i<crossings.length;i++) {
        const candidate=[(crossings[i-1]+crossings[i])/2,y],width=crossings[i]-crossings[i-1];
        if(width>widest&&inPolygon(candidate,largest)){widest=width;point=candidate;}
      }
    }
    suggested=point;
  }
  let distanceM=null;
  if(latitude!=='' && longitude!=='' && latitude!=null && longitude!=null) {
    const lat=singleCoordinate(latitude,'Latitude'),lon=singleCoordinate(longitude,'Longitude');
    const point=[origin+longitudeDelta(lon,origin),lat];
    if(local.some(p=>inPolygon(point,p)))distanceM=0;
    else {
      const project=([x,y])=>[(x-point[0])*METRES_PER_DEGREE*Math.cos(lat*RADIANS),(y-lat)*METRES_PER_DEGREE];
      distanceM=Math.min(...local.flatMap(p=>p.flatMap(r=>r.slice(1).map((b,i)=>segmentDistance([0,0],project(r[i]),project(b))))));
    }
  }
  return {latitude:suggested[1],longitude:longitudeDelta(suggested[0],0),distanceM,blocked:distanceM!=null && distanceM>2000};
}
