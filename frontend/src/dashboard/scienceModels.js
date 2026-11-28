// Preserve the scientific API's separate site/design modes and explicit unavailable values.
export function dashboardModel(data) {
  const tiles=data?.tiles || {}, existing=data?.existing || {};
  const metrics=data?.mode==='site'?tiles.site || []:tiles.metrics || [];
  return { ...data, metrics, surface:existing.surface || [], climate:existing.climate || [],
    regionalTrends:existing.trends || [], siteTrends:existing.site_trends || [],
    designs:data?.designs?.designs || (data?.scenarioCatalog || []).filter(s=>s.status==='active').map(s=>({scenario_id:s.id,name:s.name,kind:s.kind,run:s.latest_run})), directions:data?.designs?.directions || {},
    modules:data?.quality?.modules || [], datasets:data?.quality?.datasets || [],
    activity:data?.activity || [], reports:data?.reports || [], rules:data?.rules || [], hotspots:data?.hotspots || [] };
}
export function defaultScenario(scenarios) { return scenarios.find(s=>s.kind==='baseline'&&s.status==='active')?.id || ''; }
export function completedRun(runs) { return runs.find(r=>['succeeded','partially_succeeded'].includes(r.status)); }
export function selectedValue(value) { return value?.state==='available'&&value.value!=null?value.value:null; }
export const selectableRuns=runs=>runs.filter(r=>['succeeded','partially_succeeded','failed'].includes(r.status));
