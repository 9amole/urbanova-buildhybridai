// A small, ranked evidence pack built from the engine's analyse result, sized for the on-device model
// (Gemini Nano has a much smaller context than cloud models). Same idea as the engine's ev-3 pack:
// the AI may only use numbers that are in the pack, and the pack says what it left out.

const KEY_METRICS = [
  'site_area_m2', 'building_count', 'building_coverage_ratio_pct', 'green_space_pct', 'hard_surface_pct',
  'open_space_pct', 'max_building_height_m', 'max_building_floors', 'min_building_setback_m', 'floor_area_ratio',
  'climate_hot_season_mean_tmax_c', 'climate_mean_annual_TX35_days', 'climate_mean_annual_TR_days',
  'lst_site_median_c', 'lst_site_minus_surroundings_k', 'ndvi_site_mean',
];
const SEVERITY = { high: 3, moderate: 2, low: 1 };

const round = v => (typeof v === 'number' ? Math.round(v * 100) / 100 : v);

export function buildPack(response, { hotspotLimit = 5 } = {}) {
  const result = response?.result || response;
  if (!result?.designs?.length) return null;
  const designs = result.designs.map(d => {
    const metrics = {};
    for (const m of d.metrics || []) {
      if (KEY_METRICS.includes(m.metric_name) && m.state === 'available' && m.value != null) {
        metrics[m.metric_name] = { label: m.label, value: round(m.value), unit: m.unit || '' };
      }
    }
    const planning = (d.findings || []).filter(f => f.category === 'planning')
      .map(f => ({ title: f.title, severity: f.severity, summary: (f.summary || '').slice(0, 240) }));
    const hotspots = [...(d.hotspots || [])]
      .sort((a, b) => (SEVERITY[b.severity] || 0) - (SEVERITY[a.severity] || 0) || (b.area_m2 || 0) - (a.area_m2 || 0));
    const listed = hotspots.slice(0, hotspotLimit).map((h, i) => ({
      ref: `H${i + 1}`, types: h.type_labels || h.types, severity: h.severity, area_m2: round(h.area_m2),
    }));
    const rest = hotspots.slice(hotspotLimit);
    const recommendations = (d.recommendations || []).slice(0, 4).map(r => ({ title: r.title, problem: r.problem }));
    const unavailable = Object.entries(d.modules || {}).filter(([, m]) => m.status !== 'completed')
      .map(([k, m]) => ({ module: m.label || k, status: m.status, reason: m.reason }));
    return {
      design: d.design_name || d.design_id, kind: d.kind, status: d.status, metrics, planning_failures: planning,
      hotspots: listed,
      hotspots_not_listed: rest.length ? { count: rest.length, area_m2: round(rest.reduce((s, h) => s + (h.area_m2 || 0), 0)) } : null,
      recommendations, modules_not_completed: unavailable,
    };
  });
  const cmp = result.comparison?.hotspots;
  return {
    pack: 'web-ev1',
    status: result.status,
    designs,
    comparison: cmp ? Object.fromEntries(Object.entries(cmp).map(([k, v]) => [k, { count: v.count, high_count: v.high_count, located_area_m2: round(v.located_area_m2) }])) : null,
    limitations: (result.limitations || []).slice(0, 3),
  };
}

// Every number the answer uses must exist in the evidence (allowing rounding), or in the question.
const NUM = /-?\d+(?:[.,]\d+)?/g;
export function numbersIn(text) {
  return (String(text).match(NUM) || []).map(s => Number(s.replace(',', '.'))).filter(Number.isFinite);
}
export function unsupportedNumbers(answer, pack, question = '') {
  const allowed = new Set([...numbersIn(JSON.stringify(pack)), ...numbersIn(question)]);
  const close = n => [...allowed].some(a => Math.abs(a - n) <= Math.max(0.051, Math.abs(a) * 0.01) || Math.abs(Math.round(a) - n) < 1e-9);
  // Small integers (counts, list markers like "1." or "G+3") are not treated as claims.
  return [...new Set(numbersIn(answer))].filter(n => Math.abs(n) > 10 && !close(n));
}
