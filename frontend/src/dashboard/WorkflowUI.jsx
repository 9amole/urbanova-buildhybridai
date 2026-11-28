import { useEffect, useState } from 'react';
import { numberLabel, metricLabel } from './workflow';

export function Badge({ value, children }) {
  const good=['ready','active','completed','succeeded','verified','available','complete','passes','improvement','significant'];
  const bad=['failed','blocked','rejected','fails','regression','high'];
  return <span className={`wf-badge ${good.includes(value)?'ok':bad.includes(value)?'bad':''}`}>{children || String(value || 'Not assessed').replaceAll('_',' ')}</span>;
}
export function Panel({ title, subtitle, actions, children, className='' }) { return <section className={`wf-panel ${className}`}><header><div><h2>{title}</h2>{subtitle && <p>{subtitle}</p>}</div>{actions && <div className="wf-actions">{actions}</div>}</header>{children}</section>; }
export function Empty({ children }) { return <div className="wf-empty">{children}</div>; }
export function Table({ heads, children }) { return <div className="wf-table-wrap"><table><thead><tr>{heads.map(h=><th key={h}>{h}</th>)}</tr></thead><tbody>{children}</tbody></table></div>; }
export function DataError({ error }) { return error?<p className="wf-message error" role="alert">{error}</p>:<p role="status" className="wf-loading">Loading saved data…</p>; }
export function useData(loader,deps) {
  const [data,setData]=useState(null),[error,setError]=useState('');
  useEffect(()=>{let active=true;setError('');setData(null);Promise.resolve().then(loader).then(r=>active&&setData(r)).catch(e=>active&&setError(e.message || 'The service could not load this data.'));return()=>{active=false;};},deps);
  return [data,error,setData];
}
export function MetricCard({ metric, title, value, note }) { return <article className="wf-stat"><span>{title || metric?.label || metric?.name}</span><strong>{metric?metricLabel(metric):value ?? 'Not available'}</strong><small>{note || metric?.reason || [metric?.output_kind,metric?.condition].filter(Boolean).join(' · ')}</small></article>; }
export function MetricTable({ metrics }) { return <Table heads={['Indicator','Value','Source / method']}>
  {metrics.map((m,i)=><tr key={m.id || m.name || m.metric_name || i}><td>{m.label || m.name || m.metric_name}</td><td>{metricLabel(m)}{m.reason && <small className="wf-cell-note">{m.reason}</small>}</td><td>{m.output_kind || 'Saved result'}{m.method && <small className="wf-cell-note">{m.method}</small>}</td></tr>)}
</Table>; }
export function Record({ value }) {
  if(value==null)return <span>Not available</span>;
  if(typeof value!=='object')return <span>{String(value)}</span>;
  if(Array.isArray(value))return <ul className="wf-record-list">{value.map((v,i)=><li key={i}><Record value={v}/></li>)}</ul>;
  return <dl className="wf-record">{Object.entries(value).filter(([k,v])=>v!=null&&!['path','geometry','id','run_id','project_id','feature_id'].includes(k)).map(([k,v])=><div key={k}><dt>{k.replaceAll('_',' ')}</dt><dd><Record value={v}/></dd></div>)}</dl>;
}
export function ClaimList({ claims=[] }) { return <ul className="wf-claim-list">{claims.map((c,i)=><li key={i}>{typeof c==='string'?c:c.text || c.claim || c.statement}{c.based_on?.length>0 && <small className="wf-cell-note">Evidence: {c.based_on.join(', ')}</small>}</li>)}</ul>; }
export function HorizontalBars({ rows, unit='' }) {
  const max=Math.max(...rows.map(r=>Math.abs(r.value || 0)),1);
  return <div className="wf-bars">{rows.map(r=><div key={r.label}><span>{r.label}</span><div><i style={{width:`${Math.abs(r.value || 0)/max*100}%`,background:r.color || '#263f62'}}/></div><b>{r.value==null?'Not available':numberLabel(r.value)} {unit}</b></div>)}</div>;
}
export function CostValue({ cost }) {
  if(!cost)return <span>No measured option</span>;
  if(cost.status!=='priced' && cost.typical==null)return <span>Price required</span>;
  return <span>{numberLabel(cost.typical)} {cost.currency}<small className="wf-cell-note">Range {numberLabel(cost.low)}–{numberLabel(cost.high)}</small></span>;
}
