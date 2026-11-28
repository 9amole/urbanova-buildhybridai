import { useEffect, useRef, useState } from 'react';

let leafletPromise;
function loadLeaflet() {
  if (window.L) return Promise.resolve(window.L);
  if (!leafletPromise) leafletPromise = new Promise((resolve, reject) => {
    const css = document.createElement('link'); css.rel = 'stylesheet';
    css.href = 'https://unpkg.com/leaflet@1.9.4/dist/leaflet.css'; document.head.append(css);
    const script = document.createElement('script'); script.src = 'https://unpkg.com/leaflet@1.9.4/dist/leaflet.js';
    script.onload = () => resolve(window.L);
    script.onerror = () => { leafletPromise = null; reject(new Error('The map library could not load. You can still enter coordinates and GeoJSON.')); };
    document.head.append(script);
  });
  return leafletPromise;
}

export default function SiteMap({ latitude, longitude, boundary, features, basemap, onLocation, onBoundary, overlays = [], drawLabel = 'Draw boundary' }) {
  const element = useRef(null), map = useRef(null), layers = useRef([]), marker = useRef(null);
  const handlers = useRef({});
  const [ready, setReady] = useState(false), [error, setError] = useState(''), [mode, setMode] = useState('view');
  const [vertices, setVertices] = useState([]);
  handlers.current = { onLocation, mode, setVertices };
  useEffect(() => {
    let disposed = false;
    loadLeaflet().then(L => {
      if (disposed) return;
      map.current = L.map(element.current, { zoomAnimation: false }).setView([20, 10], 2);
      L.tileLayer(basemap?.url || 'https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        attribution: basemap?.attribution || '&copy; OpenStreetMap contributors', maxZoom: basemap?.max_zoom || 19,
        referrerPolicy: 'strict-origin-when-cross-origin'
      }).addTo(map.current);
      map.current.on('click', e => {
        const h = handlers.current;
        if (h.mode === 'locate') { h.onLocation?.(e.latlng.lat, e.latlng.lng); setMode('view'); }
        if (h.mode === 'draw') h.setVertices(v => [...v, [e.latlng.lng, e.latlng.lat]]);
      });
      setReady(true);
    }).catch(e => setError(e.message));
    return () => { disposed = true; map.current?.remove(); map.current = null; };
  }, []);
  useEffect(() => { setMode('view'); }, [latitude, longitude]);
  useEffect(() => {
    if (!ready || !map.current) return;
    const L = window.L, m = map.current;
    const valid = latitude !== '' && longitude !== '' && Number.isFinite(Number(latitude)) && Number.isFinite(Number(longitude));
    if (marker.current) { m.removeLayer(marker.current); marker.current = null; }
    if (valid) {
      const pos = [Number(latitude), Number(longitude)];
      marker.current = L.circleMarker(pos, { color: '#0f172a', fillColor: '#fff', fillOpacity: 1, radius: 8 }).addTo(m);
      m.setView(pos, 16);
    }
    layers.current.forEach(l => m.removeLayer(l)); layers.current = [];
    if (boundary) {
      const b = L.geoJSON(boundary, { style: { color: '#e04462', weight: 2, dashArray: '6 4', fillOpacity: .04 } }).addTo(m);
      layers.current.push(b); if (!valid) m.fitBounds(b.getBounds(), { padding: [18, 18] });
    }
    if (features) layers.current.push(L.geoJSON(features, { style: f => ({
      color: ({ building: '#6b7b8e', green_space: '#67c98e', tree: '#239664', road: '#c3c9d2', parking: '#9da5b2' })[f.properties?.feature_type] || '#809bb9',
      weight: 1, fillOpacity: .7
    }) }).addTo(m));
    if (vertices.length) layers.current.push(L.polyline(vertices.map(([x,y]) => [y,x]), { color: '#e04462' }).addTo(m));
    overlays.forEach(o => {
      if (o.geojson) layers.current.push(L.geoJSON(o.geojson, { style: f => ({ color: ({high:'#b73043',moderate:'#ddaa42',low:'#2b9c73'})[f.properties?.severity] || o.color || '#72859a',weight:2,fillOpacity:.5 }) }).addTo(m));
      else if (o.url && o.bounds) layers.current.push(L.imageOverlay(o.url, o.bounds, { opacity: .8 }).addTo(m));
    });
    const timer = setTimeout(() => m.invalidateSize(), 50);
    return () => clearTimeout(timer);
  }, [ready, latitude, longitude, boundary, features, vertices, overlays]);
  return <div className="wf-map-wrap">
    {error && <p className="wf-message error">{error}</p>}
    <div ref={element} className="wf-map" aria-label="Site location and boundary map" />
    {(onLocation || onBoundary) && <div className="wf-map-tools">
      {onLocation && <button type="button" className={mode === 'locate' ? 'active' : ''} onClick={() => setMode(mode === 'locate' ? 'view' : 'locate')}>Place pin</button>}
      {onBoundary && <><button type="button" className={mode === 'draw' ? 'active' : ''} onClick={() => { setVertices([]); setMode('draw'); }}>{drawLabel}</button>
        {mode === 'draw' && <button type="button" disabled={vertices.length < 3} onClick={() => {
          onBoundary({ type: 'Polygon', coordinates: [[...vertices, vertices[0]]] }); setVertices([]); setMode('view');
        }}>Finish polygon ({vertices.length})</button>}</>}
      {mode !== 'view' && <button type="button" onClick={() => { setVertices([]); setMode('view'); }}>Done / cancel</button>}
    </div>}
    {mode === 'draw' && <p className="wf-muted">Click each polygon corner, then finish the shape.</p>}
    {mode === 'locate' && <p className="wf-muted">Click the map to set the site pin.</p>}
  </div>;
}
