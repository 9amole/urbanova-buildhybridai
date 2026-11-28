import { science, projectHref, dateLabel, numberLabel, metricLabel, downloadScience } from './workflow';
import { dashboardModel } from './scienceModels';
import { Badge,Panel,Empty,Table,DataError,useData,MetricCard,MetricTable,ClaimList,HorizontalBars,CostValue } from './WorkflowUI';

export default function ProjectSummary({ pid,project,version,act,busy }) {
  const [response,error]=useData(async()=>{const [dashboard,scenarios]=await Promise.all([science(`/projects/${pid}/project-dashboard`),science(`/projects/${pid}/scenarios`)]);return {...dashboard,scenarioCatalog:scenarios};},[pid,version]);
  if(!response)return <DataError error={error}/>;
  const d=dashboardModel(response), link=step=>projectHref(project.id,step,['results','report','trends'].includes(step)?d.run?.id:null), ready=d.state!=='empty';
  const trends=[...d.siteTrends,...d.regionalTrends];
  return <>
    <Panel title={ready?`Latest ${d.mode==='design'?'baseline':'site'} analysis · ${d.run?.scenario || ''}`:'Project activity'} subtitle={ready?`Completed ${dateLabel(d.run?.completed_at)}. Figures below are read from this stored run.`:'Saved inputs and completed analysis runs are collected here.'} actions={<a className="wf-button" href={link('analysis')}>Run analysis</a>}>
      <div className="wf-actions"><Badge value={d.run?.status || d.state}/>{Object.entries(d.readiness || {}).map(([k,v])=><Badge key={k} value={k}>{v} {k.replaceAll('_',' ')}</Badge>)}</div>
      {d.run?.stale && <p className="wf-message">Inputs changed after this run ({d.run.stale_inputs.join(', ')}). Re-run for current results.</p>}
      {d.next_step && <p className="wf-message">{d.mode==='site'&&response.scenarioCatalog.some(s=>s.kind==='baseline'&&s.status==='active')?'A baseline is already saved. These completed results are site trends; run the baseline design analysis to add design indicators, hotspots, options and costs.':d.next_step}</p>}
      {d.mode==='design' && <div className="wf-metric-grid wf-summary-tiles">
        <MetricCard title="Design hotspots" value={response.tiles.hotspots?.assessed?response.tiles.hotspots.count:'Not assessed'} note={response.tiles.hotspots?.reason || `${response.tiles.hotspots?.high || 0} high · ${response.tiles.hotspots?.moderate || 0} moderate · ${response.tiles.hotspots?.low || 0} low`}/>
        <MetricCard title="Hotspot area" value={response.tiles.hotspots?.assessed?`${numberLabel(response.tiles.hotspot_area?.area_m2)} m²`:'Not assessed'} note={response.tiles.hotspots?.assessed?`${numberLabel(response.tiles.hotspot_area?.site_share_pct)}% of the site`:response.tiles.hotspots?.reason}/>
        {d.metrics.map(m=><MetricCard key={m.name} metric={m}/>)}
        <MetricCard title="Planning rules" value={response.tiles.rules?.checked?`${response.tiles.rules.failed} failed / ${response.tiles.rules.checked} checked`:'None verified'} note={response.tiles.rules?.checked?'Checked against sourced, verified rules':'Verify planning conditions in step 3.'}/>
        <MetricCard title="Cost of measured options" value={Object.keys(response.tiles.costs?.by_currency || {}).length?Object.entries(response.tiles.costs.by_currency).map(([c,v])=>`${numberLabel(v.typical)} ${c}`).join(' · '):'Price required'} note={response.tiles.costs?.test_prices?'Synthetic / test rates':`${response.tiles.costs?.price_required_options || 0} options need prices`}/>
      </div>}
      {d.mode==='site' && <>
        {d.metrics.some(m=>m.state==='available') && <div className="wf-metric-grid">{d.metrics.map(m=><MetricCard key={m.name} metric={m}/>)}</div>}
        {!d.metrics.some(m=>m.state==='available') && trends.length>0 && <p className="wf-message ok">This run contains long-term trends. Its results are shown below. Surface temperature, land cover and design hotspots require their own selected analyses.</p>}
      </>}
      {!ready && <Empty>No completed baseline or site analysis yet. The activity table below shows queued, running and failed runs.</Empty>}
    </Panel>
    {trends.length>0 && <Panel title="Measured long-term changes" subtitle="Site trends use Landsat inside the boundary. Regional climate trends use NASA POWER grid cells." actions={<a className="wf-button" href={link('trends')}>Open Trend Detective</a>}>
      <div className="wf-metric-grid">{trends.map((t,i)=><article className="wf-stat wf-trend-stat" key={`${t.id}-${i}`}><span>{t.name}</span><strong>{t.rate}</strong><Badge value={t.level}/><small>{t.total_text}</small></article>)}</div>
    </Panel>}
    {d.mode==='site' && d.metrics.length>0 && <Panel title="Other site indicators" subtitle="Not selected or unavailable indicators keep their original reason."><MetricTable metrics={d.metrics}/></Panel>}
    <Panel title="Design hotspots" subtitle="Every located hotspot, its main cause, and a measured option when available.">
      {!!d.hotspots.length && <><HorizontalBars rows={['high','moderate','low'].map(level=>({label:level,value:d.hotspots.filter(h=>h.severity===level).length,color:{high:'#bd303f',moderate:'#d6a33c',low:'#249b68'}[level]}))}/>
        <Table heads={['Hotspot','Type','Severity','Area','Main cause','Suggested option','Effect','Cost']}>{d.hotspots.map(h=><tr key={h.id}><td><a href={link('results')}>Hotspot {h.number}</a></td><td>{h.types?.join(', ')}</td><td><Badge value={h.severity}/></td><td>{h.site_wide?'Site wide':`${numberLabel(h.area_m2)} m²`}</td><td>{h.main_cause || 'No cause identified'}</td><td>{h.option?.title || 'No measured option'}</td><td>{h.option?.effect?`${numberLabel(h.option.effect.before)} → ${numberLabel(h.option.effect.after)} ${h.option.effect.unit || ''}`:'—'}</td><td><CostValue cost={h.option?.cost}/></td></tr>)}</Table></>}
      {!d.hotspots.length && <Empty>{d.mode==='site'?'These are existing-site results. Run a baseline design analysis with Design hotspots selected to populate this section.':ready?'No design hotspots were produced by this run.':'Run a baseline design analysis to assess hotspots.'} <a href={link('analysis')}>Choose analyses →</a></Empty>}
    </Panel>
    <Panel title="Designs side by side" subtitle="Existing-land observations do not change between designs. Only supported design indicators are compared.">
      {d.designs.length?<>
        <Table heads={['Indicator',...d.designs.map(s=>s.name)]}><tr><td>Analysis run</td>{d.designs.map(s=><td key={s.scenario_id}>{s.run?<><Badge value={s.run.status}/><small className="wf-cell-note">{dateLabel(s.run.completed_at)}</small></>:'Not analysed yet'}</td>)}</tr>
          <tr><td>Design hotspots</td>{d.designs.map(s=><td key={s.scenario_id}>{s.hotspots?.count ?? 'Not analysed'}</td>)}</tr>
          <tr><td>Failed verified rules</td>{d.designs.map(s=><td key={s.scenario_id}>{s.rules_failed ?? 'Not assessed'}</td>)}</tr>
          {Object.keys(d.designs.find(s=>s.indicators)?.indicators || {}).map(k=><tr key={k}><td>{d.designs.find(s=>s.indicators?.[k])?.indicators[k].label || k}</td>{d.designs.map(s=><td key={s.scenario_id}>{metricLabel(s.indicators?.[k])}</td>)}</tr>)}
        </Table>{response.designs?.latest_comparison?.statement && <p className="wf-message">{response.designs.latest_comparison.statement}</p>}
      </>:<Empty>No analysed baseline design yet. Uploaded plans and scenarios remain available on their own steps. <a href={link('scenarios')}>Open scenarios →</a></Empty>}
    </Panel>
    <div className="wf-grid-2 wf-panel-grid"><Panel title="Planning rules"><Table heads={['Rule','Measured','Limit','Status']}>{d.rules.map((r,i)=><tr key={i}><td>{r.label}</td><td>{r.measured==null?'Not assessed':`${numberLabel(r.measured)} ${r.unit || ''}`}</td><td>{r.limit ?? '—'}</td><td><Badge value={r.status}/><small className="wf-cell-note">{r.note}</small></td></tr>)}</Table>{!d.rules.length && <Empty>No planning checks in this run. Verify rules, then select planning compliance when analysing.</Empty>}<a className="wf-button" href={link('rules')}>3 · Planning rules</a></Panel>
      <Panel title="Data quality"><Table heads={['Analysis','Status']}>{d.modules.map(m=><tr key={m.key}><td>{m.label}<small className="wf-cell-note">{m.reason}</small></td><td><Badge value={m.status}/></td></tr>)}</Table>{!d.modules.length&&<Empty>No completed analysis modules yet.</Empty>}{d.quality?.limitations?.length>0 && <details><summary>Limitations</summary><ClaimList claims={d.quality.limitations}/></details>}</Panel></div>
    {d.insights && <Panel title="Insights" subtitle={d.insights.label}><ClaimList claims={d.insights.site_status}/><ClaimList claims={d.insights.attention_first}/></Panel>}
    <Panel title="Outputs and activity"><div className="wf-grid-2"><div><h3>Reports</h3>{d.reports.map(r=><div className="wf-download-row" key={r.id}><Badge value={r.status}/><small>{dateLabel(r.created_at)}</small>{['pdf','html'].filter(f=>r[f]).map(f=><button disabled={busy} key={f} onClick={()=>act(()=>downloadScience(`/reports/${r.id}/download?format=${f}`,`report-${r.id}.${f}`))}>{f.toUpperCase()}</button>)}</div>)}{!d.reports.length&&<Empty>No reports generated yet.</Empty>}<a className="wf-button" href={link('report')}>9 · Report</a>{d.run?.id&&<button disabled={busy} onClick={()=>act(()=>downloadScience(`/analysis-runs/${d.run.id}/export`,`urbanova-${d.run.id}.zip`))}>Download GeoJSON + CSV export</button>}</div>
      <div><h3>Latest runs</h3><Table heads={['Scenario','Status','Completed']}>{d.activity.map(r=><tr key={r.id}><td>{r.scenario || 'Site analysis'}</td><td><Badge value={r.status}/></td><td>{dateLabel(r.completed_at)}</td></tr>)}</Table>{!d.activity.length&&<Empty>No runs have been submitted.</Empty>}</div></div></Panel>
    {d.datasets.length>0 && <Panel title="Data sources"><Table heads={['Source','Dataset','Licence','Attribution']}>{d.datasets.map((s,i)=><tr key={i}><td>{s.source_id}</td><td>{s.dataset_type}</td><td>{s.license}</td><td>{s.attribution}</td></tr>)}</Table></Panel>}
  </>;
}
