import { PermitReaderPanel } from '../ai/ui';
import { useEffect, useState } from 'react';
import { api } from '../api';
import { errorText } from '../apiErrors';
import SiteMap from './SiteMap';
import { science, downloadScience, numberLabel, dateLabel, metricLabel } from './workflow';
import { defaultScenario } from './scienceModels';

export function Badge({ value }) { return <span className={`wf-badge ${['ready','active','completed','succeeded','verified','available','complete'].includes(value) ? 'ok' : ['failed','blocked','rejected'].includes(value) ? 'bad' : ''}`}>{String(value || 'Not assessed').replaceAll('_',' ')}</span>; }
export function Empty({ children }) { return <p className="wf-empty">{children}</p>; }
export function Panel({ title, subtitle, children }) { return <section className="wf-panel"><h2>{title}</h2>{subtitle && <p className="wf-muted">{subtitle}</p>}{children}</section>; }
function Table({ heads, children }) { return <div className="wf-table-wrap"><table><thead><tr>{heads.map(h => <th key={h}>{h}</th>)}</tr></thead><tbody>{children}</tbody></table></div>; }
function useData(loader, deps) {
  const [data,setData] = useState(null), [error,setError] = useState('');
  useEffect(() => { let alive = true; setError(''); setData(null);
    loader().then(r => alive && setData(r)).catch(e => alive && setError(e.message));
    return () => { alive = false; };
  }, deps);
  return [data,error];
}
function DataError({ error }) { return error ? <p role="alert" className="wf-message error">{error}</p> : <p role="status">Loading saved data…</p>; }

export function Inputs({ pid, meta, act, busy, version, refresh }) {
  const [data,error] = useData(() => Promise.all([science(`/projects/${pid}/files`),science(`/projects/${pid}/features`),science(`/projects/${pid}/rates`)]), [pid,version]);
  const [category,setCategory] = useState('urban_plan');
  if (!data) return <DataError error={error} />;
  const [files,features,rates] = data;
  const upload = e => { e.preventDefault(); const form = new FormData(e.currentTarget); act(async () => {
    const file = form.get('file'); if (!file?.size) throw new Error('Choose a file to upload.');
    try { await science(`/projects/${pid}/uploads`,form); }
    finally { await refresh(); }
  }, 'File uploaded and processed.'); };
  return <>
    <Panel title="Upload a file" subtitle={`GeoJSON, DXF (with EPSG code), planning PDF or unit-rate CSV. Maximum ${meta.max_upload_mb} MB.`}>
      <form onSubmit={upload}><div className="wf-grid-3"><label>What are you uploading?<select name="category" value={category} onChange={e => setCategory(e.target.value)}>{Object.entries(meta.upload_categories || {}).map(([k,v]) => <option key={k} value={k}>{v.label || k.replaceAll('_',' ')}</option>)}</select></label>
        <label>File<input name="file" type="file" required /></label><label>EPSG code (DXF only)<input name="epsg" placeholder="e.g. 32636" /></label></div>
        {category === 'urban_plan' && <label>When this project already has plan features<select name="plan_mode"><option value="replace">Replace with this plan (previous features stay in history)</option><option value="add">Add alongside existing features</option></select></label>}
        {category==='supplementary_raster'&&<div className="wf-grid-3"><label>Source<input name="source" required/></label><label>Variable<input name="variable" required/></label><label>Unit<input name="unit" required/></label><label>Licence<input name="license" required/></label><label>Observation date<input name="observation_date" type="date" required/></label></div>}
        <button className="wf-primary" disabled={busy}>Upload</button></form>
    </Panel>
    <Panel title={`Uploaded files (${files.length})`}><Table heads={['File','Category','Detected type','Status','Messages','Original']}>{files.map(f => <tr key={f.id}><td>{f.original_filename}</td><td>{f.category}</td><td>{f.detected_type}</td><td><Badge value={f.status} /></td><td>{errorText([...(f.validation?.warnings || []),...(f.validation?.errors || [])])}</td><td><button disabled={busy} onClick={() => act(() => downloadScience(`/files/${f.id}/original`,f.original_filename))}>Download</button>{f.validation?.outcome?.requires_unit_confirmation && <button disabled={busy} onClick={() => act(async () => { await science(`/files/${f.id}/confirm-units`,undefined,'POST'); await refresh(); })}>Confirm units in metres</button>}</td></tr>)}</Table>{!files.length && <Empty>No files uploaded. Uploads are validated and stored by the scientific service.</Empty>}</Panel>
    <Panel title={`Extracted plan features (${features.features?.filter(f => f.active).length || 0})`} subtitle="Review feature classifications and engineering dimensions before creating the baseline.">
      {features.features?.some(f=>f.active&&f.feature_type==='unclassified')&&<p className="wf-message">The plan contains unclassified features. Review the feature types below. A site boundary alone does not describe buildings, roads, trees or shade structures; design analyses need those features and their relevant heights.</p>}
      {features.quality && <details><summary>Import quality and validation</summary><Record value={features.quality} /></details>}
      <Table heads={['Feature','Type','Height (m)','Floors','Canopy radius (m)','Review','']}>{features.features?.filter(f => f.active).map(f => <FeatureRow key={f.id} feature={f} types={meta.feature_types} busy={busy} act={act} refresh={refresh} />)}</Table>
      {!features.features?.some(f => f.active) && <Empty>No extracted design geometry yet.</Empty>}
      <button disabled={busy || !features.features?.some(f => f.active)} onClick={() => act(async () => { await science(`/projects/${pid}/scenarios`,{kind:'baseline'}); await refresh(); },'Baseline saved from the imported plan.')}>Create baseline from the uploaded plan</button>
    </Panel>
    <Panel title={`Unit rates for cost estimates (${rates.length})`} subtitle="No prices are invented. Cost options remain unpriced until supported quantities have rates.">
      <Table heads={['Quantity','Rate','Unit','Currency','Price date','Source']}>{rates.map(r => <tr key={r.id}><td>{r.quantity_type}</td><td>{numberLabel(r.rate)}</td><td>{r.unit}</td><td>{r.currency}</td><td>{r.price_date}</td><td>{r.source}</td></tr>)}</Table>
      <form onSubmit={e => { e.preventDefault(); const values = Object.fromEntries(new FormData(e.currentTarget)); const spec = meta.quantity_types[values.quantity_type]; act(async () => { await science(`/projects/${pid}/rates`,{...values,unit:spec.unit,rate:Number(values.rate)}); await refresh(); },'Unit rate saved.'); }}>
        <div className="wf-grid-3"><label>Quantity<select name="quantity_type">{Object.entries(meta.quantity_types || {}).map(([k,v]) => <option key={k} value={k}>{v.label || k} ({v.unit})</option>)}</select></label><label>Rate<input name="rate" type="number" min="0" step="any" required /></label><label>Currency<input name="currency" maxLength="3" placeholder="EGP" required /></label>
          <label>Price date<input name="price_date" type="date" required /></label><label>Source<input name="source" placeholder="Supplier quote or rate source" required /></label></div><button disabled={busy}>Add rate</button>
      </form>
    </Panel>
  </>;
}
function FeatureRow({ feature: f, types, busy, act, refresh }) {
  const [edit,setEdit] = useState({ feature_type:f.feature_type, height_m:f.attributes?.height_m ?? '', floors:f.attributes?.floors ?? '', canopy_radius_m:f.attributes?.canopy_radius_m ?? '' });
  return <tr><td><small>{f.original_reference || f.id}</small></td><td><select value={edit.feature_type} onChange={e => setEdit({...edit,feature_type:e.target.value})}>{Object.entries(types || {}).map(([k,v]) => <option key={k} value={k}>{typeof v === 'string' ? v : k}</option>)}</select></td>
    {['height_m','floors','canopy_radius_m'].map(k => <td key={k}><input type="number" min="0" step="any" value={edit[k]} onChange={e => setEdit({...edit,[k]:e.target.value})} /></td>)}<td><Badge value={f.review_status} /></td><td><button disabled={busy} onClick={() => act(async () => { await science(`/features/${f.id}`,Object.fromEntries(Object.entries({...edit,review_status:'reviewed'}).map(([k,v]) => [k,v === '' ? null : v])),'PATCH'); await refresh(); },'Feature saved.')}>Save</button></td></tr>;
}

export function Rules({ pid, act, busy, version, refresh, remote }) {
  const [data,error] = useData(async () => {const [rules,p]=await Promise.all([science(`/projects/${pid}/rules`),science(`/projects/${pid}`)]);return {...rules,project:p.project};},[pid,version]);
  if (!data) return <DataError error={error} />;
  const existing=new Set(data.rules.map(r=>`${r.rule_type}|${r.value}`));
  const saveAiRules=async(found,out)=>{
    const fresh=found.filter(r=>!existing.has(`${r.rule_type}|${r.value}`));
    const where=out.source==='on_device'?'found on this device by Gemini Nano':'found by Gemini in the cloud';
    for(const r of fresh) await science(`/projects/${pid}/rules`,{rule_type:r.rule_type,value:r.value,page:r.page,exact_text:r.exact_text,source:`${out.document}, p. ${r.page} (${where})`});
    await refresh();
    return fresh.length?`${fresh.length} condition(s) added as candidates below. Verify each against its quoted wording.`:'Every condition found is already in the list.';
  };
  return <><PermitReaderPanel onRules={saveAiRules} disabled={busy}/><Panel title="Planning conditions" subtitle="Candidates from your planning document remain unverified until you review the quoted wording and source page.">
    {data.ambiguities?.map((a,i) => <p className="wf-message" key={i}>{a.message}</p>)}
    <Table heads={['Condition','Value','Source wording','Document / page','Confidence / notes','Status','Decision']}>{data.rules.map(r => <RuleCondition key={r.id} rule={r} spec={data.rule_types?.[r.rule_type]} act={act} busy={busy} refresh={refresh}/>)}</Table>
    {!data.rules.length && <Empty>No planning conditions yet. Upload a planning PDF on Inputs, or enter a sourced rule below.</Empty>}
  </Panel><Panel title="Enter a rule manually"><form onSubmit={e => { e.preventDefault(); const b = Object.fromEntries(new FormData(e.currentTarget)); act(async () => { await science(`/projects/${pid}/rules`,b); await refresh(); },'Rule added as a candidate.'); }}>
    <div className="wf-grid-2"><label>Rule<select name="rule_type">{Object.entries(data.rule_types || {}).map(([k,v]) => <option key={k} value={k}>{v.label || k}</option>)}</select></label><label>Value<input name="value" required /></label><label>Source (document, clause, authority)<input name="source" required /></label><label>Exact wording<textarea name="exact_text" required /></label></div><button className="wf-primary" disabled={busy}>Add as candidate</button>
  </form></Panel><Panel title="Supported rule types" subtitle="Each rule has a fixed operator and unit. Added rules remain candidates until verified."><div className="wf-supported-types">{Object.entries(data.rule_types || {}).map(([k,v])=><span key={k}>{v.label || k}<small>{v.operator} {v.unit}</small></span>)}</div></Panel>
  <Panel title="Area basis for ratio checks" subtitle={`Currently using ${data.project.verified_site_area_m2?'the verified document plot area':'the site boundary area'}. Boundary: ${numberLabel(data.project.site_area_m2)} m².`}><div className="wf-actions">{[['boundary','Use site boundary area'],['document','Use verified document plot area']].map(([basis,label]) => <button key={basis} disabled={busy || basis==='document'&&!data.rules.some(r=>r.rule_type==='plot_area_m2'&&r.status==='verified')} onClick={() => act(async () => { await science(`/projects/${pid}/site-area-basis`,{basis}); await refresh(); },'Area basis saved.')}>{label}</button>)}</div></Panel></>;
}
function RuleCondition({rule:r,spec,act,busy,refresh}) {
  const [value,setValue]=useState(r.value ?? r.value_text ?? '');
  return <tr><td>{spec?.label || r.rule_type}</td><td>{r.value!=null?<input aria-label={`Value for ${spec?.label || r.rule_type}`} type="number" step="any" value={value} onChange={e=>setValue(e.target.value)}/>:r.value_text} {r.unit}</td><td><q>{r.exact_text}</q></td><td>{r.document_name || r.origin}{r.page?` · p. ${r.page}`:''}{r.file_id&&<button onClick={()=>act(()=>downloadScience(`/files/${r.file_id}/original`,r.document_name || 'planning.pdf'))}>Open source document</button>}</td><td>{r.confidence}<small className="wf-cell-note">{r.notes}</small></td><td><Badge value={r.status}/></td><td>{['verified','rejected'].map(decision=><button key={decision} disabled={busy} onClick={()=>act(async()=>{if(decision==='verified'&&r.value!=null&&(value===''||!Number.isFinite(Number(value))))throw new Error('Enter the verified numeric value.');await science(`/rules/${r.id}/decision`,{decision,value:r.value!=null?Number(value):null});await refresh();},'Rule decision saved.')}>{decision==='verified'?'Verify':'Reject'}</button>)}</td></tr>;
}

export function Readiness({ pid, act, busy, version }) {
  const [scenario,setScenario] = useState(null), [assessment,setAssessment] = useState(null);
  const [scenarios,error] = useData(() => science(`/projects/${pid}/scenarios`),[pid,version]);
  const selected=scenario ?? defaultScenario(scenarios || []);
  const [automatic,checkError]=useData(()=>scenarios?science(`/projects/${pid}/readiness-check`,{scenario_id:selected || null}):Promise.resolve(null),[pid,selected,!!scenarios,version]);
  useEffect(()=>setAssessment(null),[selected,version]);
  const shown=assessment || automatic;
  const readinessCounts=(shown?.analyses || []).reduce((counts,a)=>({...counts,[a.status]:(counts[a.status] || 0)+1}),{});
  return <Panel title="What can be analysed?" subtitle="Check the actual saved inputs and provider availability before running.">
    {(error || checkError) && <DataError error={error || checkError} />}<label>For scenario<select value={selected} onChange={e => {setScenario(e.target.value);setAssessment(null);}}><option value="">Existing site (no design)</option>{scenarios?.filter(s=>s.status==='active').map(s => <option key={s.id} value={s.id}>{s.name}</option>)}</select></label>
    <button className="wf-primary" disabled={busy || !scenarios} onClick={() => act(async () => setAssessment(await science(`/projects/${pid}/readiness-check`,{ scenario_id:selected || null })), 'Readiness check completed.')}>Run the readiness check</button>
    {shown && <><div className="wf-actions">{Object.entries(readinessCounts).map(([k,v]) => <span className="wf-badge" key={k}>{v} {k.replaceAll('_',' ')}</span>)}<small className="wf-muted">Assessed {dateLabel(shown.assessed_at)}</small></div>
      {shown.global_blockers?.length>0 && <p className="wf-message">{shown.global_blockers.join(' · ')}</p>}
      <Table heads={['Analysis','Status','Missing inputs','What this prevents','Next step']}>{shown.analyses?.map(a => <tr key={a.analysis}><td>{a.label}</td><td><Badge value={a.status} /></td><td>{a.missing_inputs?.join(' · ') || '—'}</td><td>{a.what_missing_prevents || '—'}</td><td>{a.next_step}</td></tr>)}</Table></>}
  </Panel>;
}

export function Scenarios({ pid, meta, act, busy, version, refresh, remote }) {
  const [data,error] = useData(() => science(`/projects/${pid}/scenarios`),[pid,version]);
  const [selected,setSelected] = useState(null);
  const [drawType,setDrawType]=useState('green_space'),[drawHeight,setDrawHeight]=useState('');
  const selectedId=selected ?? defaultScenario(data || []);
  const [scenario,scenarioError] = useData(() => selectedId ? science(`/scenarios/${selectedId}`) : Promise.resolve(null),[selectedId,version]);
  if (!data) return <DataError error={error} />;
  const base = data.find(s => s.kind === 'baseline' && s.status === 'active');
  return <><Panel title="Scenarios" subtitle="The baseline snapshots the submitted plan. Each alternative is edited and approved separately.">
    <Table heads={['Scenario','Kind','Features','Status','Latest run','']}>{data.map(s => <tr key={s.id}><td>{s.name}</td><td>{s.kind}</td><td>{s.feature_count ?? '—'}</td><td><Badge value={s.status} /></td><td>{s.latest_run?.status || 'Not run'}</td><td><button onClick={() => setSelected(s.id)}>Open</button>{s.kind === 'alternative' && s.status === 'draft' && <button disabled={busy} onClick={() => act(async () => { await science(`/scenarios/${s.id}/approve`,undefined,'POST'); await refresh(); },'Alternative approved.')}>Approve</button>}</td></tr>)}</Table>
    {!data.length && <Empty>No scenarios yet. Upload and review the plan, then create a baseline.</Empty>}
    <button disabled={busy || !!base} onClick={() => act(async () => { const s = await science(`/projects/${pid}/scenarios`,{kind:'baseline'}); setSelected(s.id); await refresh(); },'Baseline created.')}>Create baseline from the uploaded plan</button>
  </Panel><Panel title="New alternative"><form onSubmit={e => { e.preventDefault(); const b = Object.fromEntries(new FormData(e.currentTarget)); act(async () => { const s = await science(`/projects/${pid}/scenarios`,{ ...b,kind:'alternative',from_scenario_id:base.id }); setSelected(s.id); await refresh(); },'Alternative created.'); }}><div className="wf-grid-2"><label>Alternative name<input name="name" required /></label><label>Description<input name="description" /></label></div><button className="wf-primary" disabled={busy || !base}>Create alternative from baseline</button></form></Panel>
    {scenarioError && <DataError error={scenarioError} />}
    {scenario && <Panel title={scenario.name}><p><Badge value={scenario.status} /> {scenario.kind === 'baseline' ? 'Baseline · read only' : 'Alternative design'}</p>
      {scenario.kind==='alternative'&&scenario.status==='active'&&<div className="wf-grid-2"><label>Draw a new design feature<select value={drawType} onChange={e=>setDrawType(e.target.value)}>{Object.entries(meta.feature_types).filter(([id])=>!['site_boundary','tree','unclassified'].includes(id)).map(([id,label])=><option key={id} value={id}>{label}</option>)}</select></label><label>Feature height (m, when applicable)<input type="number" min="0" step="any" value={drawHeight} onChange={e=>setDrawHeight(e.target.value)}/></label></div>}
      <SiteMap latitude={remote.project.latitude} longitude={remote.project.longitude} boundary={remote.project.boundary} features={scenario.features} basemap={meta.basemap} drawLabel="Draw design feature" onBoundary={scenario.kind==='alternative'&&scenario.status==='active'?geometry=>act(async()=>{await science(`/scenarios/${scenario.id}`,{changes:[{op:'add',geometry,properties:{feature_type:drawType,...(drawHeight!==''?{height_m:Number(drawHeight)}:{})}}]},'PATCH');await refresh();},'Design feature added to this alternative.'):undefined}/>
      <Table heads={['Feature','Type','Height (m)','Floors','Canopy radius (m)','']}>{scenario.features?.features?.map(f => <ScenarioFeature key={`${scenario.id}-${f.id}`} f={f} scenario={scenario} types={meta.feature_types} act={act} busy={busy} refresh={refresh} />)}</Table>
      {scenario.kind === 'alternative' && <><form onSubmit={e => { e.preventDefault(); const form = new FormData(e.currentTarget); act(async () => { await science(`/scenarios/${scenario.id}/import`,form); await refresh(); },'Features added to the alternative.'); }}><label>Add features from GeoJSON<input name="file" type="file" accept=".geojson,.json" required /></label><button disabled={busy}>Add to this alternative</button></form>
        {scenario.status === 'draft' && <button className="wf-primary" disabled={busy} onClick={() => act(async () => { await science(`/scenarios/${scenario.id}/approve`,undefined,'POST'); await refresh(); },'Alternative approved.')}>Approve alternative</button>}
      </>}
    </Panel>}
  </>;
}
function ScenarioFeature({ f, scenario, types, act, busy, refresh }) {
  const [edit,setEdit]=useState({feature_type:f.properties?.feature_type || 'unclassified',height_m:f.properties?.height_m ?? '',floors:f.properties?.floors ?? '',canopy_radius_m:f.properties?.canopy_radius_m ?? ''});
  const readOnly=scenario.kind==='baseline'||scenario.status!=='active';
  const send=changes=>act(async()=>{await science(`/scenarios/${scenario.id}`,{changes},'PATCH');await refresh();},'Alternative feature updated.');
  return <tr><td><small>{f.id}</small></td><td><select disabled={readOnly} value={edit.feature_type} onChange={e=>setEdit(v=>({...v,feature_type:e.target.value}))}>{Object.entries(types).map(([id,label])=><option key={id} value={id}>{label}</option>)}</select></td>{['height_m','floors','canopy_radius_m'].map(k=><td key={k}><input type="number" step="any" min="0" value={edit[k]} disabled={readOnly} onChange={e=>setEdit(v=>({...v,[k]:e.target.value}))}/></td>)}<td>{!readOnly&&<><button disabled={busy} onClick={()=>send([{op:'update',feature_id:f.id,properties:Object.fromEntries(Object.entries(edit).map(([k,v])=>[k,k==='feature_type'?v:v===''?null:Number(v)]))}])}>Apply</button><button disabled={busy} onClick={()=>send([{op:'remove',feature_id:f.id}])}>Remove</button></>}</td></tr>;
}

export function RunAnalysis({ pid, remote, meta, act, busy, version, refresh, onResults, trends = false }) {
  const [data,error] = useData(() => Promise.all([science(`/projects/${pid}/scenarios`),science(`/projects/${pid}/analysis-runs`)]),[pid,version]);
  const [scenario,setScenario] = useState(null), [modules,setModules] = useState(trends ? ['climate_trends','site_trends'] : meta.default_config?.modules || meta.runnable_modules || []);
  const selectedScenario=trends?'':scenario ?? defaultScenario(data?.[0] || []);
  const [readiness,readinessError]=useData(()=>data?science(`/projects/${pid}/readiness-check`,{scenario_id:selectedScenario || null}):Promise.resolve(null),[pid,selectedScenario,!!data,version]);
  const [jobs,setJobs] = useState([]), [pollError,setPollError] = useState('');
  const [config,setConfig] = useState({context_buffer_m:meta.default_config?.context_buffer_m ?? 500,lst_buffer_m:meta.default_config?.lst_buffer_m ?? 1000,max_scene_cloud_pct:meta.default_config?.max_scene_cloud_pct ?? 40,satellite_years:meta.default_config?.satellite_years ?? 3});
  const [hotMonths,setHotMonths]=useState(''),[solarDate,setSolarDate]=useState(''),[downscale,setDownscale]=useState(false);
  const jobIds = jobs.map(j => j.id).join(',');
  const running = jobs.some(j => ['queued','running'].includes(j.status));
  useEffect(() => {
    if (!jobIds || !running) return;
    let disposed = false, timer;
    const poll = async () => {
      try {
        const next = await Promise.all(jobIds.split(',').map(id => science(`/jobs/${id}`)));
        if (disposed) return;
        setJobs(next);setPollError('');
        if (next.some(j => ['queued','running'].includes(j.status))) timer = setTimeout(poll,2000);
        else await refresh();
      } catch(e) { if (!disposed) {setPollError(e.message);timer = setTimeout(poll,5000);} }
    }; poll(); return () => { disposed = true; clearTimeout(timer); };
  },[jobIds,running]);
  useEffect(() => {
    if (!data || jobs.length) return;
    const pending = data[1].filter(r => r.job_id && ['queued','running'].includes(r.status));
    if (pending.length) setJobs(pending.map(r => ({id:r.job_id,status:r.status,run_id:r.id})));
  },[data]);
  if (!data) return <DataError error={error} />;
  const [scenarios,runs] = data, designOnly = meta.design_only_modules || [];
  const available=Object.fromEntries((readiness?.analyses || []).map(a=>[a.analysis,a]));
  const blocked=m=>['blocked','not_in_this_build'].includes(available[m]?.status) || (!selectedScenario&&designOnly.includes(m));
  const selectedModules = modules.filter(m => !blocked(m));
  const run = all => act(async () => {
    if (!selectedModules.length) throw new Error('Select at least one analysis.');
    const effective={...config,modules:selectedModules};
    if(hotMonths.trim()){const months=hotMonths.split(',').map(x=>Number(x.trim()));if(months.some(x=>!Number.isInteger(x)||x<1||x>12))throw new Error('Hot months must be a comma-separated list of month numbers 1–12.');effective.hot_months=months;}
    if(solarDate)effective.solar_date=solarDate;
    if(downscale)effective.lst_downscale=true;
    const result = await science(`/projects/${pid}/analysis-runs${all ? '/all-scenarios' : ''}`,{scenario_id:selectedScenario || null,config:effective});
    const list = Array.isArray(result) ? result : [result];
    setJobs(list.map(r => ({id:r.job_id,status:'queued',run_id:r.id,progress:0}))); await refresh();
  },'Analysis submitted. Progress below comes from the running jobs.');
  return <><Panel title={trends ? 'Run the Trend Detective' : 'Run analysis'} subtitle="Runs use the confirmed site and saved inputs. No result exists until the scientific service produces it.">
    {!remote.project.location_confirmed && <p className="wf-message">Confirm the location on Site first.</p>}
    {!trends && <label>What to analyse<select value={selectedScenario} onChange={e => setScenario(e.target.value)}><option value="">Existing site · no design needed</option>{scenarios.filter(s => s.status === 'active').map(s => <option key={s.id} value={s.id}>{s.name}</option>)}</select></label>}
    {!trends&&<p className="wf-muted">{selectedScenario?'Full design analysis. Baseline and alternatives must use identical settings before comparing.':'Site analysis excludes design indicators and hotspots. Choose the baseline above to analyse an uploaded design.'}</p>}
    {readinessError&&<DataError error={readinessError}/>}
    <div className="wf-grid-2 wf-module-grid">{(trends ? ['climate_trends','site_trends'] : meta.runnable_modules || []).map(m => <div key={m}><label className="wf-check"><input type="checkbox" checked={modules.includes(m) && !blocked(m)} disabled={blocked(m)} onChange={e => setModules(v => e.target.checked ? [...v,m] : v.filter(x => x !== m))} />{meta.analyses?.[m] || m.replaceAll('_',' ')}{available[m]&&<Badge value={available[m].status}/>}</label>{blocked(m)&&<small className="wf-cell-note">{available[m]?.missing_inputs?.join(' · ') || 'Choose a design scenario.'}</small>}</div>)}</div>
    <details><summary>Advanced settings</summary><div className="wf-grid-3">{Object.entries(config).map(([k,v]) => <label key={k}>{({context_buffer_m:'Context study buffer (m)',lst_buffer_m:'Surroundings buffer (m)',max_scene_cloud_pct:'Maximum cloud cover (%)',satellite_years:'Satellite years'})[k]}<input type="number" step="any" value={v} onChange={e => setConfig(c => ({...c,[k]:Number(e.target.value)}))} /></label>)}<label>Hot months override<input placeholder="e.g. 6,7,8" value={hotMonths} onChange={e=>setHotMonths(e.target.value)}/></label><label>Shade analysis date<input type="date" value={solarDate} onChange={e=>setSolarDate(e.target.value)}/></label></div><label className="wf-check"><input type="checkbox" checked={downscale} onChange={e=>setDownscale(e.target.checked)}/>Experimental LST downscaling to 30 m · modelled, subject to validation</label></details>
    <div className="wf-actions"><button className="wf-primary" disabled={busy || running || !readiness || !selectedModules.length || !remote.project.location_confirmed} onClick={() => run(false)}>{trends ? 'Run the trend detective' : 'Run the analysis'}</button>
      {!trends && <button disabled={busy || running || !readiness || !selectedModules.length || !remote.project.location_confirmed || !scenarios.some(s => s.status === 'active')} onClick={() => run(true)}>Run all active scenarios with these settings</button>}</div>
  </Panel>{!!jobs.length && <Panel title="Progress">{pollError && <p className="wf-message error">Progress temporarily unavailable: {pollError}. Retrying…</p>}{jobs.map(j => <div className="wf-job" key={j.id}><Badge value={j.status} /><span>{j.stage || 'Waiting for worker'}</span><progress max="1" value={j.progress || 0} /><p>{j.error_details || ''}</p></div>)}</Panel>}
  <Panel title="Analysis runs"><Table heads={['Run','Scenario','Status','Started','Completed','']}>{runs.map(r => <tr key={r.id}><td><small>{r.id}</small></td><td>{scenarios.find(s => s.id === r.scenario_id)?.name || 'Existing site'}</td><td><Badge value={r.status} />{Object.keys(r.stale_modules || {}).length > 0 && <span className="wf-badge">Inputs changed · re-run</span>}</td><td>{dateLabel(r.started_at)}</td><td>{dateLabel(r.completed_at)}</td><td><button disabled={['queued','running'].includes(r.status)} onClick={() => onResults(r.id)}>Open results</button></td></tr>)}</Table>{!runs.length && <Empty>No analysis runs yet.</Empty>}</Panel>{trends && <TrendReadout runs={runs} version={version}/>}</>;
}

function TrendReadout({ runs, version }) {
  const run=runs.find(r=>['succeeded','partially_succeeded'].includes(r.status));
  const [bundle,error]=useData(()=>run?science(`/analysis-runs/${run.id}`):Promise.resolve(null),[run?.id,version]);
  if(!run)return null;
  if(error)return <DataError error={error}/>;
  if(!bundle)return <p role="status">Loading stored trends…</p>;
  return <TrendPanels modules={bundle.run.module_status}/>;
}
function TrendPanels({ modules }) {
  return <>{[['site_trends','Site trends · Landsat within the boundary'],['climate_trends','Regional climate trends · NASA POWER']].map(([id,title])=>{
    const mod=modules?.[id];if(!mod || mod.status==='skipped')return null;
    return <Panel key={id} title={title} subtitle="Historical observations and statistical trends describe the past; they are not forecasts."><Badge value={mod.status}/>{mod.reason && <p>{mod.reason}</p>}
      {mod.details?.rows?.map(row=>{
        const annual=(row.annual || []).map(p=>({year:Number(p.year ?? p[0]),value:Number(p.value ?? p[1])})).filter(p=>Number.isFinite(p.year)&&Number.isFinite(p.value));
        const years=annual.map(p=>p.year),values=annual.map(p=>p.value),x0=Math.min(...years),x1=Math.max(...years),y0=Math.min(...values),y1=Math.max(...values);
        const points=annual.map(p=>`${15+(p.year-x0)/(x1-x0 || 1)*570},${130-(p.value-y0)/(y1-y0 || 1)*110}`).join(' ');
        return <article className="wf-finding" key={row.id}><h3>{row.name}</h3><p><Badge value={row.verdict?.level}/><b> {row.verdict?.rate}</b> · {row.verdict?.range}</p><p>{row.verdict?.headline} {row.verdict?.why}</p>
          {annual.length>1 && <><svg viewBox="0 0 600 155" role="img" aria-label={`${row.name}: annual values from ${x0} to ${x1}`} style={{width:'100%',height:160}}><line x1="15" x2="585" y1="130" y2="130" stroke="#dce1e8"/><polyline points={points} fill="none" stroke="#284d78" strokeWidth="2"/><text x="15" y="152" fontSize="10" fill="#8a93a0">{x0}</text><text x="550" y="152" fontSize="10" fill="#8a93a0">{x1}</text><text x="16" y="13" fontSize="10" fill="#8a93a0">{numberLabel(y1)} {row.unit}</text></svg><p className="wf-muted">Saved yearly values; the quoted rate and uncertainty come from the scientific service's statistical tests.</p></>}
          <details><summary>Significance, coverage and limitations</summary><Record value={{tests:row.verdict?.tests,total_change:row.verdict?.total_text,p_mann_kendall:row.p_mann_kendall,p_t_test:row.p_t_test,period:row.period,notes:row.notes}}/></details>
        </article>;
      })}
      {!mod.details?.rows?.length && <Empty>No trend series was available in this run.</Empty>}
    </Panel>;
  })}</>;
}

export function Record({ value }) {
  if (value == null) return <span>Not available</span>;
  if (typeof value !== 'object') return <span>{String(value)}</span>;
  if (Array.isArray(value)) return <ul className="wf-record-list">{value.map((v,i) => <li key={i}><Record value={v} /></li>)}</ul>;
  return <dl className="wf-record">{Object.entries(value).filter(([k,v]) => v != null && !['path','geometry','id','run_id','project_id','feature_id'].includes(k)).map(([k,v]) => <div key={k}><dt>{k.replaceAll('_',' ')}</dt><dd><Record value={v} /></dd></div>)}</dl>;
}

