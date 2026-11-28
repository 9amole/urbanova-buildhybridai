import { useEffect, useState } from 'react';
import { science,numberLabel,dateLabel,projectHref } from './workflow';
import { singleCoordinate } from './siteLocation';
import { Badge,Panel,Empty,DataError,useData,MetricCard,ClaimList } from './WorkflowUI';
import ResultMap from './ResultMap';

function decimalYear(date) {const [year,month]=date.split('-').map(Number);return year+((month || 1)-.5)/12;}
export function TrendChart({ row }) {
  if(!row)return null;
  const monthly=(row.series || []).filter(p=>p.value!=null).map(p=>({x:decimalYear(p.date),y:p.value,date:p.date}));
  const annual=(row.annual || []).filter(p=>p.value!=null).map(p=>({x:p.year+.5,y:p.value,date:String(p.year)}));
  const points=monthly.length?monthly:annual;
  if(!points.length)return <Empty>No time series was available for this variable.</Empty>;
  const xs=points.map(p=>p.x),ys=points.map(p=>p.y),xmin=Math.min(...xs),xmax=Math.max(...xs),ymin=Math.min(...ys),ymax=Math.max(...ys),padding=Math.max((ymax-ymin)*.1,.001);
  const x=v=>55+(v-xmin)/(xmax-xmin || 1)*615,y=v=>230-(v-ymin+padding)/(ymax-ymin+padding*2)*205;
  const line=row.trend_line, path=list=>list.map(p=>`${x(p.x)},${y(p.y)}`).join(' ');
  const band=line&&Number.isFinite(line.ci_low_slope)&&Number.isFinite(line.ci_high_slope)?[
    {x:line.t0,y:line.y_mean+(line.t0-line.t_mean)*line.ci_low_slope},
    {x:line.t1,y:line.y_mean+(line.t1-line.t_mean)*line.ci_low_slope},
    {x:line.t1,y:line.y_mean+(line.t1-line.t_mean)*line.ci_high_slope},
    {x:line.t0,y:line.y_mean+(line.t0-line.t_mean)*line.ci_high_slope}]:null;
  return <div className="wf-trend-chart"><svg viewBox="0 0 700 270" role="img" aria-label={`${row.name || 'Trend'} over ${Math.floor(xmin)} to ${Math.floor(xmax)}`}>
    {[0,.25,.5,.75,1].map(f=>{const value=ymin+(ymax-ymin)*f;return <g key={f}><line x1="55" x2="670" y1={y(value)} y2={y(value)} stroke="#edf0f4"/><text x="4" y={y(value)+3}>{numberLabel(value)}</text></g>;})}
    {band&&<polygon points={path(band)} fill="#f4b544" opacity=".25"/>}
    {monthly.length>0&&<polyline points={path(monthly)} fill="none" stroke="#bec4cb" strokeWidth=".8"/>}
    {annual.length>0&&<polyline points={path(annual)} fill="none" stroke="#182431" strokeWidth="1.8"/>}
    {line&&<line x1={x(line.t0)} y1={y(line.y0)} x2={x(line.t1)} y2={y(line.y1)} stroke="#edaa32" strokeWidth="2.5"/>}
    {annual.map(p=><circle key={p.date} cx={x(p.x)} cy={y(p.y)} r="2" fill="#182431"><title>{p.date}: {p.y} {row.unit}</title></circle>)}
    {[0,.25,.5,.75,1].map(f=><text key={f} x={x(xmin+(xmax-xmin)*f)} y="255" textAnchor="middle">{Math.floor(xmin+(xmax-xmin)*f)}</text>)}
  </svg><div className="wf-chart-legend"><span>Monthly series</span><span>Yearly mean</span><span>Sen's slope & 95% range</span></div><p className="wf-muted">{row.deseasonalised?'Difference from each month’s normal (seasonal cycle removed).':'Recorded values.'} {row.unit}</p></div>;
}
function asTrend(response) {
  const r=response?.result;if(!r?.ok)return null;
  return {...r,name:response.variable.name,unit:response.variable.unit,id:response.variable.id,
    p_mann_kendall:r.mann_kendall?.p_value,p_t_test:r.ols?.p_value,total_change:r.rate?.total_change};
}
function saveCsv(row) {
  const rows=[['date','value','unit'],...(row.series || []).map(p=>[p.date,p.value,row.unit])];
  const url=URL.createObjectURL(new Blob([rows.map(r=>r.map(v=>JSON.stringify(v ?? '')).join(',')).join('\n')],{type:'text/csv'}));
  const a=document.createElement('a');a.href=url;a.download=`trend-${row.id}.csv`;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
}
export default function ProjectTrends({pid,project,remote,meta,act,busy,version,refresh,initialRun}) {
  const linkParams=new URLSearchParams(location.hash.split('?')[1] || '');
  const [catalog,catError]=useData(()=>science('/detective/catalog'),[]);
  const [runs,runsError]=useData(()=>pid?science(`/projects/${pid}/analysis-runs`):Promise.resolve([]),[pid,version]);
  const [selectedRun,setSelectedRun]=useState(initialRun || '');
  useEffect(()=>{if(initialRun)setSelectedRun(initialRun);},[initialRun]);
  const runId=selectedRun || runs?.find(r=>['succeeded','partially_succeeded'].includes(r.status))?.id;
  const [bundle,bundleError]=useData(()=>runId?science(`/analysis-runs/${runId}`):Promise.resolve(null),[runId,version]);
  const regional=bundle?.run.module_status.climate_trends?.details?.rows || [],siteRows=bundle?.run.module_status.site_trends?.details?.rows || [];
  const [variable,setVariable]=useState(linkParams.get('variable') || 't2m_max'),[siteVariable,setSiteVariable]=useState('lst'),[live,setLive]=useState(null),[map,setMap]=useState(null);
  const [latitude,setLatitude]=useState(remote?.project.latitude==null?linkParams.get('lat') || '':String(remote.project.latitude)),[longitude,setLongitude]=useState(remote?.project.longitude==null?linkParams.get('lon') || '':String(remote.project.longitude));
  const [deseason,setDeseason]=useState(linkParams.get('deseason')!=='false'),[start,setStart]=useState(Number(linkParams.get('start') || 1981)),[question,setQuestion]=useState(''),[answer,setAnswer]=useState(null),[job,setJob]=useState(null),[pollError,setPollError]=useState('');
  const stored=regional.find(r=>r.id===variable),row=live&&live.variable.id===variable?asTrend(live):stored;
  const currentSite=siteRows.find(r=>r.id===siteVariable);
  const copyLink=()=>act(async()=>{const link=new URL(location.href),path=pid?projectHref(project.id,'trends',runId):'#/detective',params=new URLSearchParams({variable,start:String(start),deseason:String(deseason),...(!pid?{lat:latitude,lon:longitude}:{})});link.hash=path+(path.includes('?')?'&':'?')+params;await navigator.clipboard.writeText(link.href);},'Investigation link copied.');
  const investigate=async(id=variable,options={})=>{
    const lat=singleCoordinate(latitude,'Latitude'),lon=singleCoordinate(longitude,'Longitude');
    const data=await science('/detective/trend',{lat,lon,variable:id,start_year:start,end_year:catalog.last_year,deseasonalise:options.deseason ?? deseason});
    setLive(data);setVariable(id);setMap(null);
  };
  const runProject=()=>act(async()=>{const run=await science(`/projects/${pid}/analysis-runs`,{scenario_id:null,config:{modules:['climate_trends','site_trends']}});setJob({id:run.job_id,status:'queued',progress:0,runId:run.id});},'Trend investigation submitted. Progress comes from its saved job.');
  useEffect(()=>{
    if(!job?.id || !['queued','running'].includes(job.status))return;
    let active=true,timer;
    const poll=async()=>{try{const next=await science(`/jobs/${job.id}`);if(!active)return;setPollError('');setJob({...next,runId:job.runId});if(['queued','running'].includes(next.status))timer=setTimeout(poll,2000);else {setSelectedRun(job.runId);await refresh();}}catch(e){if(active){setPollError(e.message);timer=setTimeout(poll,5000);}}};poll();return()=>{active=false;clearTimeout(timer);};
  },[job?.id,job?.status]);
  if(!catalog)return <DataError error={catError}/>;
  const variables=catalog.variables || [],canInvestigate=latitude!==''&&longitude!=='';
  const primaryVariables=['t2m_max','t2m','t2m_min','precip','rh','sun'].map(id=>variables.find(v=>v.id===id)).filter(Boolean);
  const chosen=variables.find(v=>v.id===variable),siteLayers=(bundle?.layers || []).filter(l=>l.module==='site_trends');
  const regionalPoint=live?.variable.id===variable?live.point:{lat:Number(latitude),lon:Number(longitude)};
  const regionalPeriod={start_year:live?.variable.id===variable?live.request.start_year:row?.period?.first_year || start,end_year:live?.variable.id===variable?live.request.end_year:row?.period?.last_year || catalog.last_year};
  const selectVariable=id=>{setVariable(id);setMap(null);if(regional.some(r=>r.id===id)&&deseason){setLive(null);}else if(canInvestigate)act(()=>investigate(id));};
  return <>
    <Panel title="Trend Detective" subtitle="Is it changing, how fast, and is the change significant? Historical trends describe the past; they are not forecasts." actions={<><button disabled={!canInvestigate||busy} onClick={copyLink}>Copy link</button><button disabled={!row} onClick={()=>saveCsv(row)}>Download CSV</button><button className="wf-primary" disabled={busy||!!job&&['queued','running'].includes(job.status)||pid&&!remote.project.location_confirmed||!pid&&!canInvestigate} onClick={()=>pid?runProject():act(()=>investigate())}>Run trend detective</button></>}>
      {pid&&<p>{project.name} · {remote.project.latitude}, {remote.project.longitude}{remote.project.location_confirmed?' · Location confirmed':' · Confirm the site location first'}</p>}
      {!pid&&<div className="wf-grid-3"><label>Latitude<input type="number" step="any" value={latitude} onChange={e=>setLatitude(e.target.value)}/></label><label>Longitude<input type="number" step="any" value={longitude} onChange={e=>setLongitude(e.target.value)}/></label><p className="wf-muted">Enter one coordinate per field, then run an investigation. NASA POWER describes a regional grid cell, not a street.</p></div>}
      {pid&&runs?.length>0&&<label>Saved project investigation<select value={runId || ''} onChange={e=>{setSelectedRun(e.target.value);setLive(null);setMap(null);}}>{runs.filter(r=>['succeeded','partially_succeeded'].includes(r.status)).map(r=><option key={r.id} value={r.id}>{dateLabel(r.completed_at)} · {r.scenario_id?'Design analysis':'Site analysis'} · {r.status}</option>)}</select></label>}
      {(runsError || bundleError)&&<DataError error={runsError || bundleError}/>}
      {job&&<div className="wf-job"><Badge value={job.status}/><span>{job.stage}</span><progress value={job.progress || 0} max="1"/>{pollError&&<p>{pollError} · retrying</p>}{job.error_details&&<p className="wf-message error">{job.error_details}</p>}</div>}
    </Panel>
    <div className="wf-detective-layout"><aside className="wf-detective-sidebar"><Panel title="Place"><b>{pid?project.name:'Your investigation'}</b><p>{latitude || '—'}, {longitude || '—'}</p><Badge value="regional">NASA POWER regional cell</Badge></Panel><Panel title="Variable"><div className="wf-variable-list">{primaryVariables.map(v=><button key={v.id} className={variable===v.id?'active':''} disabled={busy} onClick={()=>selectVariable(v.id)}><b>{v.name}</b><small>{regional.find(r=>r.id===v.id)?.verdict.rate || 'Investigate this variable'}</small></button>)}</div><label>Investigate another variable<select value={variable} disabled={busy} onChange={e=>selectVariable(e.target.value)}>{variables.map(v=><option key={v.id} value={v.id}>{v.name}</option>)}</select></label></Panel><Panel title="Options"><label className="wf-check"><input type="checkbox" checked={deseason} disabled={busy} onChange={e=>{setDeseason(e.target.checked);if(canInvestigate)act(()=>investigate(variable,{deseason:e.target.checked}));}}/>Remove seasonal cycle</label><label>Start year<input type="number" min="1981" max={catalog.last_year} value={start} onChange={e=>setStart(Number(e.target.value))}/></label><button disabled={busy||!canInvestigate} onClick={()=>act(()=>investigate())}>Apply investigation settings</button></Panel></aside>
      <div>{row?<><Panel title={row.name || chosen?.name} subtitle={row.definition}><div className="wf-verdict"><h2>{row.verdict?.headline}</h2><Badge value={row.verdict?.level}/><p>{row.verdict?.rate} · {row.verdict?.range}</p><p>{row.verdict?.why} {row.verdict?.total_text}</p><small className="wf-muted">Regional point {regionalPoint.lat}, {regionalPoint.lon} · {regionalPeriod.start_year}–{regionalPeriod.end_year}</small></div><TrendChart row={row}/></Panel>
        <div className="wf-metric-grid wf-four-stats"><MetricCard title="Rate per decade" value={row.verdict?.rate}/><MetricCard title="Total change" value={row.verdict?.total} note={row.verdict?.total_text}/><MetricCard title="Mann–Kendall p" value={row.p_mann_kendall==null?'Not available':row.p_mann_kendall<.001?'< 0.001':numberLabel(row.p_mann_kendall,3)} note="Corrected for year-to-year persistence"/><MetricCard title="t-test p" value={row.p_t_test==null?'Not available':row.p_t_test<.001?'< 0.001':numberLabel(row.p_t_test,3)} note="Corrected for year-to-year persistence"/></div>
        <div className="wf-grid-2 wf-panel-grid"><Panel title="Where is it changing?" subtitle="Test the surrounding NASA cells using the same variable and period." actions={<button disabled={busy} onClick={()=>act(async()=>setMap(await science('/detective/map',{...regionalPoint,variable,...regionalPeriod}))) }>Where is it changing?</button>}>{map?<RegionalGrid data={map}/>:<Empty>Run the regional map investigation to see measured changes around this point.</Empty>}</Panel>
        <Panel title="By season" subtitle="How does the long-term rate differ between calendar months?" actions={!row.seasons?.length?<button disabled={busy} onClick={()=>act(()=>investigate())}>Load seasonal breakdown</button>:null}>{row.seasons?.length?<SeasonBars seasons={row.seasons} unit={row.unit}/>:<Empty>Load the regional investigation's monthly breakdown. No monthly rates are inferred from yearly averages.</Empty>}</Panel></div>
        {row.notes?.length>0&&<Panel title="Source limitations"><ClaimList claims={row.notes}/></Panel>}
      </>:<Panel title="Regional investigation"><Empty>{live?.result?.reason || 'Select a variable and run the investigation. Saved project trends appear here when the corresponding module has completed.'}</Empty></Panel>}</div></div>
    {pid&&<><Panel title="Site trends inside the boundary" subtitle="Landsat observations within the saved polygon; separate from regional climate trends." actions={<div className="wf-actions">{[['lst','Surface temperature'],['diff','Site minus surroundings'],['ndvi','Greenness (NDVI)']].map(([id,label])=><button key={id} className={siteVariable===id?'wf-primary':''} onClick={()=>setSiteVariable(id)}>{label}</button>)}</div>}>{currentSite?<><h3>{currentSite.name}</h3><p><Badge value={currentSite.verdict.level}/> <b>{currentSite.verdict.rate}</b> · {currentSite.verdict.range}</p><p>{currentSite.verdict.headline} {currentSite.verdict.why}</p><TrendChart row={currentSite}/><ClaimList claims={currentSite.notes || []}/></>:<Empty>{bundle?.run.module_status.site_trends?.reason || 'No site trend series yet. Confirm a boundary and run the Trend Detective for this project.'}</Empty>}</Panel>
      {siteLayers.length>0&&<Panel title="Site change maps"><ResultMap key={runId} bundle={{...bundle,layers:siteLayers}} project={remote.project} basemap={meta.basemap}/></Panel>}
      <Panel title="Ask about the trends"><form onSubmit={e=>{e.preventDefault();if(runId)act(async()=>setAnswer(await science(`/analysis-runs/${runId}/ask`,{question})));}}><label>Question<input value={question} onChange={e=>setQuestion(e.target.value)} placeholder="Is the site losing green cover?" required/></label><button className="wf-primary" disabled={busy||!runId}>Ask about this investigation</button></form>{answer&&<div className="wf-chat">{typeof answer.answer==='string'?<p>{answer.answer}</p>:<ClaimList claims={answer.answer || []}/>}<small>{answer.generated_by || answer.label}</small></div>}</Panel></>}
  </>;
}
function RegionalGrid({data}) {
  const cells=data.cells || [];if(!cells.length)return <Empty>No regional cells returned.</Empty>;
  const xs=[...new Set(cells.map(c=>c.lon))].sort((a,b)=>a-b),ys=[...new Set(cells.map(c=>c.lat))].sort((a,b)=>b-a),max=Math.max(...cells.map(c=>Math.abs(c.per_decade || 0)),.001);
  return <><p>{data.summary}</p><svg className="wf-regional-grid" viewBox={`0 0 ${xs.length*25} ${ys.length*25}`} role="img" aria-label="NASA POWER regional trend cells">{cells.map((c,i)=><rect key={i} x={xs.indexOf(c.lon)*25} y={ys.indexOf(c.lat)*25} width="24" height="24" fill={c.per_decade>=0?'#d84548':'#3f82b4'} fillOpacity={(c.level==='significant'?.5:.2)+Math.abs(c.per_decade || 0)/max*.4}><title>{c.lat}, {c.lon}: {c.per_decade} {data.variable.unit} per decade · {c.level}</title></rect>)}</svg><p className="wf-muted">Red: increasing · blue: decreasing. Stronger color = faster change; faded cells have weaker evidence. {data.fdr?`Significance uses FDR q = ${data.fdr.q}.`:''} Cell size {data.cell_size?.lat}° × {data.cell_size?.lon}°. {data.source?.attribution}</p></>;
}
function SeasonBars({seasons,unit}) {
  const max=Math.max(...seasons.map(s=>Math.abs(s.per_decade)),.001);
  return <><svg className="wf-season-chart" viewBox="0 0 480 175" role="img" aria-label="Rate per decade for each calendar month"><line x1="10" y1="100" x2="470" y2="100" stroke="#cbd3df"/>{seasons.map((s,i)=>{const h=Math.abs(s.per_decade)/max*70,x=15+i*38;return <g key={s.month}><rect x={x} y={s.per_decade>=0?100-h:100} width="24" height={Math.max(h,1)} fill="#456181" opacity={s.significant?1:.35}><title>{s.name}: {s.per_decade} {unit} per decade · p = {s.p_value}</title></rect><text x={x+12} y="160" textAnchor="middle">{s.name.slice(0,3)}</text></g>;})}</svg><p className="wf-muted">{unit} per decade. Strong bars have monthly t-test p &lt; 0.05 (exploratory, uncorrected). The main verdict uses both persistence-corrected tests.</p></>;
}

export function GlobalTrends({route}) {
  const [meta,error]=useData(()=>science('/meta'),[]),[busy,setBusy]=useState(false),[message,setMessage]=useState(''),[messageError,setMessageError]=useState(false);
  const act=async(fn,success)=>{setBusy(true);setMessage('');try{const result=await fn();if(success){setMessage(success);setMessageError(false);}return result;}catch(e){setMessage(e.message);setMessageError(true);}finally{setBusy(false);}};
  if(!meta)return <DataError error={error}/>;
  return <div className="wf"><nav className="wf-step-nav"><a className={route.sub!=='hotspots'?'active':''} href="#/detective">Trend workspace</a><a className={route.sub==='hotspots'?'active':''} href="#/detective/hotspots">Hotspots & significance</a></nav>{route.sub==='hotspots'&&<p className="wf-message">Investigate a place and variable, then choose “Where is it changing?” for the regional significance map. Design hotspots for a project are shown in its Results step.</p>}{message&&<p className={`wf-message ${messageError?'error':'ok'}`} role={messageError?'alert':'status'}>{message}</p>}<ProjectTrends meta={meta} busy={busy} act={act} version={0} refresh={async()=>{}}/></div>;
}
