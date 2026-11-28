import { useEffect, useRef, useState } from 'react';
import { api } from '../api';
import SiteMap from './SiteMap';
import { numberLabel } from './workflow';

export function LayerLegend({ legend }) {
  if(!legend)return null;
  if(legend.type==='continuous') {
    const palettes={inferno:'#000004,#420a68,#932667,#dd513a,#fca50a,#fcffa4',RdBu_r:'#053061,#4393c3,#f7f7f7,#d6604d,#67001f',BrBG:'#543005,#bf812d,#f5f5f5,#35978f,#003c30',viridis:'#440154,#3b528b,#21918c,#5ec962,#fde725'};
    return <div className="wf-gradient-legend"><i style={{background:`linear-gradient(90deg,${palettes[legend.cmap] || '#eee,#666'})`}}/><span>{numberLabel(legend.min,4)} — {numberLabel(legend.max,4)} {legend.unit}</span>{!palettes[legend.cmap]&&<small>Source color scale: {legend.cmap || 'not specified'}</small>}</div>;
  }
  return <div className="wf-map-legend">{(legend.classes || []).map((c,i)=><span key={i}><i style={{background:c.color || '#8295a9'}}/>{c.label}</span>)}</div>;
}
export default function ResultMap({ bundle,project,basemap,features }) {
  const [enabled,setEnabled]=useState({}),[loaded,setLoaded]=useState({}),[errors,setErrors]=useState({});
  const urls=useRef([]),runId=bundle.run.id;
  useEffect(()=>{setEnabled(Object.fromEntries(bundle.layers.filter(l=>l.module==='hotspots').map(l=>[l.id,true])));setLoaded({});setErrors({});return()=>{urls.current.forEach(URL.revokeObjectURL);urls.current=[];};},[runId]);
  const ids=Object.keys(enabled).filter(id=>enabled[id]).join(',');
  useEffect(()=>{
    let active=true;
    for(const id of ids.split(',').filter(Boolean)) {
      if(loaded[id])continue;
      const layer=bundle.layers.find(l=>l.id===id);
      api.workflow(`/layers/${id}/data`,{raw:true}).then(async response=>{
        let data;
        if(response.payload.type.includes('json'))data={geojson:JSON.parse(await response.payload.text()),color:layer.legend?.classes?.length===1?layer.legend.classes[0].color:null};
        else {const url=URL.createObjectURL(response.payload);urls.current.push(url);data={url,bounds:layer.bounds?[[layer.bounds.south,layer.bounds.west],[layer.bounds.north,layer.bounds.east]]:null};}
        if(active)setLoaded(v=>({...v,[id]:data}));
      }).catch(e=>active&&setErrors(v=>({...v,[id]:e.message})));
    }
    return()=>{active=false;};
  },[ids,runId]);
  const selected=Object.entries(loaded).filter(([id])=>enabled[id]).map(([,value])=>value);
  return <div className="wf-results-map"><SiteMap latitude={project.latitude} longitude={project.longitude} boundary={project.boundary} features={features} basemap={basemap} overlays={selected}/>
    <aside><h3>Map layers</h3><p className="wf-muted">Enable layers from this saved run. No layer is simulated.</p>{bundle.layers.map(l=><div className="wf-layer-item" key={l.id}><label className="wf-check"><input type="checkbox" checked={!!enabled[l.id]} onChange={e=>setEnabled(v=>({...v,[l.id]:e.target.checked}))}/>{l.name}</label>{enabled[l.id]&&<><small>{l.output_kind}</small>{!loaded[l.id]&&!errors[l.id]&&<p role="status">Loading layer…</p>}{errors[l.id]&&<p className="wf-message error">{errors[l.id]}</p>}<LayerLegend legend={l.legend}/></>}</div>)}{!bundle.layers.length&&<p className="wf-empty">No map layers were produced. The stored design geometry is shown when available.</p>}
      {bundle.layers.some(l=>l.module==='hotspots')&&<div className="wf-map-legend"><span><i style={{background:'#b73043'}}/>High severity</span><span><i style={{background:'#ddaa42'}}/>Moderate severity</span><span><i style={{background:'#2b9c73'}}/>Low severity</span></div>}
    </aside></div>;
}
