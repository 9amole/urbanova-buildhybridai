import { useEffect, useState } from 'react';
import { api } from '../api';
import { navigate } from '../router';
import { science, projectHref, numberLabel, dateLabel, metricLabel, boundaryOf } from './workflow';

function SiteThumbnail({ project, image, imageLabel }) {
  if (image) return <div className="wf-project-preview"><img className="wf-project-image" src={image} alt={imageLabel || 'Saved analysis layer'}/><span>{imageLabel}</span></div>;
  let points = '';
  try {
    const g = boundaryOf(project.site?.boundaryGeoJson);
    const ring = g?.type === 'Polygon' ? g.coordinates[0] : g?.coordinates[0][0];
    if (ring?.length) {
      const xs=ring.map(p=>p[0]),ys=ring.map(p=>p[1]),minX=Math.min(...xs),maxX=Math.max(...xs),minY=Math.min(...ys),maxY=Math.max(...ys);
      const scale=Math.min(220/(maxX-minX || 1),95/(maxY-minY || 1));
      points=ring.map(([x,y])=>`${150+(x-(maxX+minX)/2)*scale},${72-(y-(maxY+minY)/2)*scale}`).join(' ');
    }
  } catch { /* Invalid stored geometry is handled on site setup. */ }
  return <div className="wf-project-preview"><svg viewBox="0 0 300 150" aria-hidden="true">
    <defs><pattern id={`grid-${project.id}`} width="30" height="30" patternUnits="userSpaceOnUse"><path d="M30 0H0V30" fill="none" stroke="#d9e1e8" /></pattern></defs>
    <rect width="300" height="150" fill={`url(#grid-${project.id})`} />{points && <polygon points={points} fill="#e2e9ed" stroke="#8293a4" strokeDasharray="5 4" />}
    {project.site?.latitude != null && !points && <circle cx="150" cy="75" r="7" fill="#0f172a" />}</svg><span>{points ? 'Saved site boundary' : project.site?.latitude != null ? 'Saved location' : 'Location not set'} · no thermal layer yet</span></div>;
}
export default function ProjectCatalog() {
  const [projects, setProjects] = useState([]), [page, setPage] = useState(1), [pages, setPages] = useState(1);
  const [total, setTotal] = useState(0), [loading, setLoading] = useState(true), [error, setError] = useState('');
  const [summaries, setSummaries] = useState({}), [showNew, setShowNew] = useState(false), [creating, setCreating] = useState(false);
  const [name, setName] = useState(''), [description, setDescription] = useState('');
  useEffect(() => {
    let active = true;
    setLoading(true); setError(''); setSummaries({});
    api.projects.list({ page, pageSize: 12 }).then(r => {
      if (active) { setProjects(r.items || []); setPages(r.totalPages || 1); setTotal(r.totalCount || 0); }
    }).catch(e => active && setError(e.message)).finally(() => active && setLoading(false));
    return () => { active = false; };
  }, [page]);
  useEffect(() => {
    let active = true; const urls = [];
    projects.filter(p => p.scientificProjectId).forEach(async p => {
      try {
        const pid = p.scientificProjectId;
        const [runs, dashboard] = await Promise.all([science(`/projects/${pid}/analysis-runs`), science(`/projects/${pid}/project-dashboard`)]);
        const summary = { runs, dashboard };
        const latest = runs.find(r=>r.id===dashboard.run?.id) || runs.find(r => ['succeeded', 'partially_succeeded'].includes(r.status));
        if (latest) {
          const bundle = await science(`/analysis-runs/${latest.id}`);
          summary.metrics = bundle.metrics;
          const layer = bundle.layers.find(l => l.layer_kind === 'raster' && l.module === 'surface_heat') || bundle.layers.find(l=>l.layer_kind==='raster'&&l.module==='site_trends');
          if (layer) {
            try {
              const r = await api.workflow(`/layers/${layer.id}/data`, { raw: true });
              summary.image = URL.createObjectURL(r.payload); urls.push(summary.image);
              summary.imageLabel=layer.name;
            } catch(e) {summary.imageError=e.message;}
          }
        }
        if (active) setSummaries(s => ({ ...s, [p.id]: summary }));
      } catch (e) { if (active) setSummaries(s => ({ ...s, [p.id]: { error: e.message } })); }
    });
    return () => { active = false; urls.forEach(u => URL.revokeObjectURL(u)); };
  }, [projects]);
  const create = async e => {
    e.preventDefault(); setCreating(true); setError('');
    try { const p = await api.projects.create({ name: name.trim(), description }); navigate(projectHref(p.id)); }
    catch (err) { setError(err.message); } finally { setCreating(false); }
  };
  const completed = Object.values(summaries).filter(s => s.runs?.some(r => ['succeeded', 'partially_succeeded'].includes(r.status))).length;
  const runsCount = Object.values(summaries).reduce((n,s) => n + (s.runs?.length || 0), 0);
  const pendingScience=projects.some(p=>p.scientificProjectId && !summaries[p.id]);
  const unavailableScience=Object.values(summaries).some(s=>s.error);
  const analysisCount=value=>pendingScience?'…':unavailableScience?'Unavailable':value;
  return <div className="wf">
    <header className="wf-page-head"><div><h1>Dashboard</h1><p>Manage your urban projects and run environmental analyses.</p></div>
      <button className="wf-primary" onClick={() => setShowNew(true)}>+ Create New Project</button></header>
    <div className="wf-stat-grid">
      {[['Your projects', loading?'…':total, 'Saved in the project database'], ['Analysis runs', analysisCount(runsCount), 'Saved runs for projects on this page'],
        ['Analysed projects', analysisCount(completed), 'Completed or partially completed runs on this page'], ['Awaiting setup', loading?'…':projects.filter(p => !p.scientificProjectId).length, 'Projects on this page']].map(([label,value,note]) =>
        <article className="wf-stat" key={label}><span>{label}</span><strong>{value}</strong><small>{note}</small></article>)}
    </div>
    {error && <p className="wf-message error" role="alert">{error}</p>}
    {loading ? <p role="status">Loading your saved projects…</p> : <>
      <header className="wf-section-head"><div><h2>Your Active Projects</h2><p>{total} saved project{total === 1 ? '' : 's'}</p></div></header>
      <div className="wf-project-grid">{projects.map(p => {
        const s = summaries[p.id], metrics = s?.metrics || [];
        const analysed = s?.runs?.some(r => ['succeeded', 'partially_succeeded'].includes(r.status));
        const get = key => metrics.find(m => m.metric_name === key);
        const trends=s?.dashboard?.existing;
        const showTrends=!get('lst_site_median_c') && (trends?.site_trends?.length || trends?.trends?.length);
        const cardMetrics=showTrends ? [['SITE HEAT TREND',trends.site_trends?.find(t=>t.id==='lst')?.rate],['REGIONAL HEAT TREND',trends.trends?.find(t=>t.id==='t2m_max')?.rate],['GREENNESS TREND',trends.site_trends?.find(t=>t.id==='ndvi')?.rate]] : [['SURFACE TEMP',metricLabel(get('lst_site_median_c'))],['ΔT VS SURROUNDINGS',metricLabel(get('lst_site_minus_surroundings_k'))],['HOT CLUSTER',metricLabel(get('lst_site_hot_cluster_share_pct'))]];
        return <article className="wf-project-card" key={p.id}>
          <SiteThumbnail project={p} image={s?.image} imageLabel={s?.imageLabel}/>
          <div className="wf-project-title"><h3>{p.name}</h3><span className={`wf-badge ${analysed ? 'ok' : ''}`}>{s?.error ? 'Results unavailable' : analysed ? 'Analysed' : p.scientificProjectId ? s ? 'Site saved' : 'Loading results…' : 'Draft'}</span></div>
          <p className="wf-muted">{[p.site?.city, p.site?.country].filter(Boolean).join(', ') || 'Set the project location'}{p.site?.latitude != null ? ` · ${numberLabel(p.site.latitude, 4)}, ${numberLabel(p.site.longitude, 4)}` : ''}</p>
          <div className="wf-card-metrics">{cardMetrics.map(([label,value]) =>
            <div key={label}><small>{label}</small><b>{value || 'Not available'}</b></div>)}</div>
          {s?.error && <p className="wf-muted">Analysis service unavailable. Your project is saved.</p>}
          <footer><small>Updated · {dateLabel(p.updatedAt)}</small><a href={projectHref(p.id)}>Open project →</a></footer>
        </article>;
      })}<button className="wf-project-add" onClick={() => setShowNew(true)}><b>+</b><h3>Create a new project</h3><span>Save a project, then set its site and boundary.</span></button></div>
      {pages > 1 && <div className="wf-actions"><button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Previous</button><span>Page {page} of {pages}</span><button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Next</button></div>}
    </>}
    {showNew && <div className="wf-modal" role="dialog" aria-modal="true" aria-labelledby="new-project-title"><form className="wf-panel" onSubmit={create}>
      <h2 id="new-project-title">Create a new project</h2><p>Save the project first. Set its location, boundary and inputs in Project Setup.</p>
      <label>Project name<input autoFocus required maxLength="160" value={name} onChange={e => setName(e.target.value)} /></label>
      <label>Description (optional)<textarea maxLength="1800" value={description} onChange={e => setDescription(e.target.value)} /></label>
      <div className="wf-actions"><button type="button" onClick={() => setShowNew(false)}>Cancel</button><button className="wf-primary" disabled={creating || !name.trim()}>{creating ? 'Saving…' : 'Create project & open setup'}</button></div>
    </form></div>}
  </div>;
}
