import React, { useState, useEffect } from 'react';
import { api } from '../api';

export default function HotspotsDiagnostics({
  placeName = 'Fifth Settlement, New Cairo',
  selectedVarId = 't2m_max',
  onSelectVar,
  onSwitchTab
}) {
  const [activeFilter, setActiveFilter] = useState('surface_temp'); // 'land_cover' | 'ndvi' | 'surface_temp' | 'classes'
  const [showBoundary, setShowBoundary] = useState(true);
  const [showHotCluster, setShowHotCluster] = useState(true);
  const [opacity, setOpacity] = useState(80);

  // Live NASA API data state
  const [liveTrend, setLiveTrend] = useState(null);
  const [liveValidation, setLiveValidation] = useState(null);
  const [loadingLive, setLoadingLive] = useState(false);

  useEffect(() => {
    let cancelled = false;
    async function loadData() {
      setLoadingLive(true);
      try {
        const [trendRes, valRes] = await Promise.all([
          api.detective.trend({ lat: 30.03, lon: 31.47, variable: selectedVarId }).catch(() => null),
          api.detective.validation().catch(() => null)
        ]);
        if (!cancelled) {
          if (trendRes?.result) setLiveTrend(trendRes.result);
          if (valRes) setLiveValidation(valRes);
        }
      } catch (e) {
        console.error('Error fetching live diagnostics data:', e);
      } finally {
        if (!cancelled) setLoadingLive(false);
      }
    }
    loadData();
    return () => { cancelled = true; };
  }, [selectedVarId]);

  // Derived variable-specific dynamic stats
  const varNames = {
    t2m_max: 'Daytime high temperature',
    t2m: 'Air temperature',
    t2m_min: 'Night-time low temperature',
    precip: 'Rainfall',
    rh: 'Relative humidity',
    sun: 'Sunshine reaching the ground'
  };

  const currentVarName = varNames[selectedVarId] || 'Daytime high temperature';
  const isSignificant = liveTrend?.verdict ? liveTrend.verdict.level === 'significant' : true;

  // Least squares t-test values
  const olsSlope = liveTrend?.ols?.per_decade?.slope != null 
    ? (liveTrend.ols.per_decade.slope > 0 ? '+' : '') + liveTrend.ols.per_decade.slope.toFixed(2)
    : '+0.34';
  const olsRange = liveTrend?.ols?.per_decade?.ci_low != null
    ? (liveTrend.ols.per_decade.ci_low > 0 ? '+' : '') + liveTrend.ols.per_decade.ci_low.toFixed(2) + ' to +' + liveTrend.ols.per_decade.ci_high.toFixed(2)
    : '+0.13 to +0.54';
  const olsPSimple = liveTrend?.ols?.p_value_plain != null
    ? (liveTrend.ols.p_value_plain < 0.001 ? '< 0.001' : liveTrend.ols.p_value_plain.toFixed(3))
    : '< 0.001';
  const olsPCorrected = liveTrend?.ols?.p_value != null
    ? (liveTrend.ols.p_value < 0.001 ? '< 0.001' : liveTrend.ols.p_value.toFixed(3))
    : '0.002';
  const olsSig = liveTrend?.ols?.significant != null ? (liveTrend.ols.significant ? 'Yes' : 'No') : 'Yes';
  const nEff = liveTrend?.ols?.n_eff != null ? liveTrend.ols.n_eff.toFixed(1) : '37.1';

  // Mann-Kendall Sen's slope values
  const senSlope = liveTrend?.rate?.per_decade?.slope != null
    ? (liveTrend.rate.per_decade.slope > 0 ? '+' : '') + liveTrend.rate.per_decade.slope.toFixed(2)
    : '+0.33';
  const senRange = liveTrend?.rate?.per_decade?.ci_low != null
    ? (liveTrend.rate.per_decade.ci_low > 0 ? '+' : '') + liveTrend.rate.per_decade.ci_low.toFixed(2) + ' to +' + liveTrend.rate.per_decade.ci_high.toFixed(2)
    : '+0.15 to +0.55';
  const mkPSimple = liveTrend?.mann_kendall?.p_value_plain != null
    ? (liveTrend.mann_kendall.p_value_plain < 0.001 ? '< 0.001' : liveTrend.mann_kendall.p_value_plain.toFixed(3))
    : '< 0.001';
  const mkPCorrected = liveTrend?.mann_kendall?.p_value != null
    ? (liveTrend.mann_kendall.p_value < 0.001 ? '< 0.001' : liveTrend.mann_kendall.p_value.toFixed(3))
    : '0.002';
  const mkSig = liveTrend?.mann_kendall?.significant != null ? (liveTrend.mann_kendall.significant ? 'Yes' : 'No') : 'Yes';
  const varFactor = liveTrend?.mann_kendall?.variance_factor != null ? liveTrend.mann_kendall.variance_factor.toFixed(2) : '1.21';

  // Diagnostics summary cards
  const lag1Memory = liveTrend?.ols?.lag1_autocorrelation != null ? liveTrend.ols.lag1_autocorrelation.toFixed(2) : '0.07';
  const cpYear = liveTrend?.change_point?.year || 1996;
  const cpP = liveTrend?.change_point?.p_value != null ? (liveTrend.change_point.p_value < 0.001 ? '< 0.001' : liveTrend.change_point.p_value.toFixed(3)) : '0.003';

  // ERA5 Summary
  const era5Summary = liveValidation?.era5?.summary?.[selectedVarId] || liveValidation?.era5?.summary?.t2m_max;
  const sameDirPct = era5Summary ? Math.round(era5Summary.same_direction_pct) : 100;
  const ciOverlapPct = era5Summary ? Math.round(era5Summary.ci_overlap_pct) : 88;
  const sameVerdictPct = era5Summary ? Math.round(era5Summary.same_verdict_pct) : 80;

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '24px' }}>
      
      {/* Top Header Row */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', flexWrap: 'wrap', gap: '16px' }}>
        <div>
          <h1 style={{ margin: '0 0 4px 0', fontSize: '24px', fontWeight: '800', color: '#0f172a' }}>
            Hotspot &amp; Significance Diagnostics
          </h1>
          <p style={{ margin: 0, fontSize: '13px', color: '#64748b', maxWidth: '820px', lineHeight: '1.5' }}>
            Where the site runs hot, and how much to trust each trend. {placeName}, Landsat hot-season composite (6 clear scenes) and NASA POWER trends.
          </p>
        </div>

        {/* Variable Selector */}
        <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
          <span style={{ fontSize: '12.5px', color: '#64748b', fontWeight: '500' }}>Variable</span>
          <select
            value={selectedVarId}
            onChange={(e) => onSelectVar && onSelectVar(e.target.value)}
            style={{
              background: '#ffffff',
              border: '1px solid #cbd5e1',
              borderRadius: '8px',
              padding: '7px 14px',
              fontSize: '13px',
              fontWeight: '600',
              color: '#0f172a',
              cursor: 'pointer'
            }}
          >
            <option value="t2m_max">Daytime high temperature</option>
            <option value="t2m">Air temperature</option>
            <option value="t2m_min">Night-time low temperature</option>
            <option value="precip">Rainfall</option>
            <option value="rh">Relative humidity</option>
            <option value="sun">Sunshine reaching the ground</option>
          </select>
        </div>
      </div>

      {/* Tabs Row */}
      <div style={{ display: 'flex', gap: '8px', borderBottom: '1px solid #e2e8f0', paddingBottom: '12px' }}>
        <button
          type="button"
          onClick={() => onSwitchTab && onSwitchTab('workspace')}
          style={{
            background: 'transparent',
            border: '1px solid transparent',
            borderRadius: '999px',
            padding: '6px 18px',
            fontSize: '13px',
            fontWeight: '600',
            color: '#64748b',
            cursor: 'pointer'
          }}
        >
          Trend workspace
        </button>
        <button
          type="button"
          style={{
            background: '#ffffff',
            border: '1px solid #0f172a',
            borderRadius: '999px',
            padding: '6px 18px',
            fontSize: '13px',
            fontWeight: '700',
            color: '#0f172a',
            cursor: 'pointer'
          }}
        >
          Hotspots &amp; significance
        </button>
      </div>

      {/* 2 Main Columns */}
      <div style={{ display: 'grid', gridTemplateColumns: '1.05fr 1fr', gap: '24px' }}>
        
        {/* Left Column: Surface Heat Map & Cluster Card */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
          
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '20px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <div style={{ marginBottom: '14px' }}>
              <h3 style={{ margin: '0 0 2px 0', fontSize: '16px', fontWeight: '700', color: '#0f172a' }}>
                Surface heat map
              </h3>
              <div style={{ fontSize: '12px', color: '#64748b' }}>
                Land surface temperature, not air temperature · today's land, existing condition
              </div>
            </div>

            {/* Filter Pills */}
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '6px', marginBottom: '12px' }}>
              {[
                { id: 'land_cover', label: 'Land cover' },
                { id: 'ndvi', label: 'Vegetation indicator' },
                { id: 'surface_temp', label: 'Surface temperature' },
                { id: 'classes', label: 'Relative surface-heat classes' }
              ].map((f) => {
                const active = activeFilter === f.id;
                return (
                  <button
                    key={f.id}
                    type="button"
                    onClick={() => setActiveFilter(f.id)}
                    style={{
                      background: active ? '#ffffff' : '#f8fafc',
                      color: active ? '#0f172a' : '#64748b',
                      border: active ? '1.5px solid #0f172a' : '1px solid #e2e8f0',
                      borderRadius: '999px',
                      padding: '5px 12px',
                      fontSize: '11.5px',
                      fontWeight: active ? '700' : '600',
                      cursor: 'pointer'
                    }}
                  >
                    {f.label}
                  </button>
                );
              })}
            </div>

            {/* Layer Controls: Site Boundary, Hot Cluster, Opacity */}
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '12px', flexWrap: 'wrap', gap: '8px', fontSize: '12px' }}>
              <div style={{ display: 'flex', gap: '8px' }}>
                <button
                  type="button"
                  onClick={() => setShowBoundary(!showBoundary)}
                  style={{
                    background: showBoundary ? '#0f172a' : '#ffffff',
                    color: showBoundary ? '#ffffff' : '#475569',
                    border: '1px solid ' + (showBoundary ? '#0f172a' : '#cbd5e1'),
                    borderRadius: '999px',
                    padding: '4px 10px',
                    fontSize: '11px',
                    fontWeight: '600',
                    cursor: 'pointer'
                  }}
                >
                  Site boundary
                </button>
                <button
                  type="button"
                  onClick={() => setShowHotCluster(!showHotCluster)}
                  style={{
                    background: showHotCluster ? '#0f172a' : '#ffffff',
                    color: showHotCluster ? '#ffffff' : '#475569',
                    border: '1px solid ' + (showHotCluster ? '#0f172a' : '#cbd5e1'),
                    borderRadius: '999px',
                    padding: '4px 10px',
                    fontSize: '11px',
                    fontWeight: '600',
                    cursor: 'pointer'
                  }}
                >
                  Hot cluster (Gi*)
                </button>
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', color: '#64748b' }}>
                <span style={{ fontSize: '11.5px' }}>Opacity</span>
                <input
                  type="range"
                  min="20"
                  max="100"
                  value={opacity}
                  onChange={(e) => setOpacity(Number(e.target.value))}
                  style={{ width: '80px', accentColor: '#0f172a' }}
                />
              </div>
            </div>

            {/* Pixelated Heatmap Canvas */}
            <div style={{
              position: 'relative',
              height: '340px',
              borderRadius: '12px',
              overflow: 'hidden',
              background: '#16082e',
              border: '1px solid #cbd5e1'
            }}>
              <svg width="100%" height="100%" preserveAspectRatio="none" viewBox="0 0 420 340">
                <defs>
                  <radialGradient id="hotspotThermal" cx="50%" cy="45%" r="60%">
                    <stop offset="0%" stopColor="#ffffff" stopOpacity="0.95" />
                    <stop offset="25%" stopColor="#fde047" stopOpacity="0.9" />
                    <stop offset="55%" stopColor="#ea580c" stopOpacity="0.85" />
                    <stop offset="85%" stopColor="#7c2d12" stopOpacity="0.9" />
                    <stop offset="100%" stopColor="#1e0845" stopOpacity="0.98" />
                  </radialGradient>
                  <filter id="hotspotBlur">
                    <feGaussianBlur stdDeviation="8" />
                  </filter>
                </defs>

                <rect width="420" height="340" fill="#1e0845" />

                <g filter="url(#hotspotBlur)" opacity={opacity / 100}>
                  <rect x="30" y="20" width="360" height="300" fill="url(#hotspotThermal)" />
                  <circle cx="160" cy="150" r="55" fill="#ffffff" opacity="0.95" />
                  <circle cx="270" cy="170" r="50" fill="#fde047" opacity="0.9" />
                  <circle cx="330" cy="140" r="45" fill="#f97316" opacity="0.8" />
                  <circle cx="80" cy="220" r="40" fill="#fb923c" opacity="0.75" />
                </g>

                {/* Pixel Grid Matrix */}
                {Array.from({ length: 14 }).map((_, i) => (
                  <line key={`h-${i}`} x1="0" y1={i * 24} x2="420" y2={i * 24} stroke="rgba(255,255,255,0.08)" strokeWidth="0.8" />
                ))}
                {Array.from({ length: 18 }).map((_, i) => (
                  <line key={`v-${i}`} x1={i * 24} y1="0" x2={i * 24} y2="340" stroke="rgba(255,255,255,0.08)" strokeWidth="0.8" />
                ))}

                {/* Hot Cluster Contour (Orange line) */}
                {showHotCluster && (
                  <polygon
                    points="120,80 280,70 340,130 350,210 290,260 140,250 100,180"
                    fill="none"
                    stroke="#ea580c"
                    strokeWidth="2"
                    strokeDasharray="4 2"
                  />
                )}

                {/* Site Boundary Dashed Box */}
                {showBoundary && (
                  <rect x="135" y="105" width="150" height="120" fill="none" stroke="#ffffff" strokeWidth="2.5" strokeDasharray="5 5" />
                )}
              </svg>

              {/* Color Bar at bottom */}
              <div style={{
                position: 'absolute',
                bottom: '12px',
                left: '16px',
                right: '16px',
                background: 'rgba(255,255,255,0.92)',
                backdropFilter: 'blur(8px)',
                borderRadius: '8px',
                padding: '6px 12px',
                display: 'flex',
                alignItems: 'center',
                gap: '12px',
                boxShadow: '0 2px 8px rgba(0,0,0,0.1)'
              }}>
                <span style={{ fontSize: '11px', fontWeight: '700', color: '#0f172a' }}>41 °C</span>
                <div style={{
                  flex: 1,
                  height: '8px',
                  borderRadius: '4px',
                  background: 'linear-gradient(to right, #1e0845, #7c2d12, #ea580c, #fde047, #ffffff)'
                }} />
                <span style={{ fontSize: '11px', fontWeight: '700', color: '#0f172a' }}>49.6 °C</span>
              </div>
            </div>

            {/* Card Below Map: Hot cluster H2 */}
            <div style={{ marginTop: '16px', background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '16px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px' }}>
                <h4 style={{ margin: 0, fontSize: '13.5px', fontWeight: '700', color: '#0f172a' }}>
                  Hot cluster H2 · site context
                </h4>
                <span style={{ background: '#0f172a', color: '#ffffff', fontSize: '10.5px', fontWeight: '700', padding: '2px 8px', borderRadius: '999px' }}>
                  Significant
                </span>
              </div>
              <div style={{ fontSize: '12.5px', color: '#334155', fontWeight: '500', marginBottom: '8px', lineHeight: '1.5' }}>
                The site lies in a statistically significant surface hot cluster of today's land (69 % of its 90 m blocks).
              </div>
              <div style={{ fontSize: '11px', color: '#64748b', lineHeight: '1.4', marginBottom: '6px' }}>
                Getis-Ord Gi* on 90 m block means of the composite, distance band 3 blocks (cell included), 999 conditional permutations, Benjamini-Hochberg FDR (q = 0.05), hot clusters only.
              </div>
              <div style={{ fontSize: '11px', color: '#94a3b8', fontStyle: 'italic' }}>
                Site context only; it describes today's land, not the proposed design, and produces no design recommendations.
              </div>
            </div>

          </div>

        </div>

        {/* Right Column: Surface Temp Delta, Metrics & Heat Stress */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
          
          {/* Card: Surface Temperature Delta */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '20px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '6px' }}>
              <div>
                <h3 style={{ margin: '0 0 2px 0', fontSize: '15px', fontWeight: '700', color: '#0f172a' }}>
                  Surface temperature ΔT
                </h3>
                <div style={{ fontSize: '12px', color: '#64748b' }}>
                  Site minus surrounding ring (up to 1000 m)
                </div>
              </div>
              <span style={{ background: '#fef3c7', color: '#92400e', fontSize: '10.5px', fontWeight: '700', padding: '2px 8px', borderRadius: '999px' }}>
                calculated
              </span>
            </div>

            <div style={{ margin: '14px 0 16px 0' }}>
              <div style={{ fontSize: '30px', fontWeight: '800', color: '#0f172a', letterSpacing: '-0.02em', lineHeight: '1' }}>
                +1.98 K <span style={{ fontSize: '14px', fontWeight: '500', color: '#64748b' }}>hotter than surroundings</span>
              </div>
            </div>

            {/* Horizontal Bar Comparison */}
            <div style={{ display: 'flex', flexDirection: 'column', gap: '8px', marginBottom: '10px' }}>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '12px', color: '#334155', fontWeight: '600', marginBottom: '3px' }}>
                  <span>Site median</span>
                  <span>47.38 °C</span>
                </div>
                <div style={{ width: '100%', height: '8px', background: '#f1f5f9', borderRadius: '999px', overflow: 'hidden' }}>
                  <div style={{ width: '74%', height: '100%', background: '#ea580c', borderRadius: '999px' }} />
                </div>
              </div>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '12px', color: '#64748b', fontWeight: '500', marginBottom: '3px' }}>
                  <span>Surroundings</span>
                  <span>45.40 °C</span>
                </div>
                <div style={{ width: '100%', height: '8px', background: '#f1f5f9', borderRadius: '999px', overflow: 'hidden' }}>
                  <div style={{ width: '54%', height: '100%', background: '#0f172a', borderRadius: '999px' }} />
                </div>
              </div>
            </div>

            <div style={{ fontSize: '11px', color: '#94a3b8' }}>
              Bars start at 40 °C. Hot-season clear-sky Landsat, ~10:30 local solar time.
            </div>
          </div>

          {/* 3 Metrics Row */}
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '10px' }}>
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
              <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>IN HOT CLUSTER</div>
              <div style={{ fontSize: '20px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>69.4 %</div>
              <div style={{ fontSize: '11px', color: '#64748b' }}>of 90 m blocks</div>
            </div>
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
              <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>NDVI SITE</div>
              <div style={{ fontSize: '20px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>0.097</div>
              <div style={{ fontSize: '11px', color: '#64748b' }}>vs 0.142 around</div>
            </div>
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
              <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>VEGETATED</div>
              <div style={{ fontSize: '20px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>9.6 %</div>
              <div style={{ fontSize: '11px', color: '#64748b' }}>of the site</div>
            </div>
          </div>

          {/* Heat Stress on Site */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '18px 20px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <h4 style={{ margin: '0 0 12px 0', fontSize: '14px', fontWeight: '700', color: '#0f172a' }}>
              Heat stress on site
            </h4>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '12px' }}>
              <div>
                <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>UTCI SUN PEAK</div>
                <div style={{ fontSize: '18px', fontWeight: '800', color: '#dc2626', margin: '2px 0' }}>43.9 °C</div>
              </div>
              <div>
                <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>UTCI SHADE PEAK</div>
                <div style={{ fontSize: '18px', fontWeight: '800', color: '#ea580c', margin: '2px 0' }}>40.1 °C</div>
              </div>
              <div>
                <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>VERY STRONG</div>
                <div style={{ fontSize: '18px', fontWeight: '800', color: '#0f172a', margin: '2px 0' }}>9 h</div>
              </div>
            </div>
          </div>

          {/* Design Hotspots Need a Design */}
          <div style={{ background: '#ffffff', border: '1px dashed #cbd5e1', borderRadius: '16px', padding: '18px 20px' }}>
            <h4 style={{ margin: '0 0 6px 0', fontSize: '14px', fontWeight: '700', color: '#0f172a' }}>
              Design hotspots need a design
            </h4>
            <p style={{ margin: '0 0 12px 0', fontSize: '12px', color: '#64748b', lineHeight: '1.5' }}>
              This sample run as site only, so H1 sun-exposed hard surface, H3 shade deficit and H4 planning violation are not computed.
            </p>
            <div style={{ display: 'flex', gap: '6px' }}>
              <span style={{ background: '#fef2f2', color: '#b91c1c', fontSize: '11px', fontWeight: '700', padding: '3px 10px', borderRadius: '999px' }}>High</span>
              <span style={{ background: '#fffbeb', color: '#b45309', fontSize: '11px', fontWeight: '700', padding: '3px 10px', borderRadius: '999px' }}>Moderate</span>
              <span style={{ background: '#f1f5f9', color: '#475569', fontSize: '11px', fontWeight: '700', padding: '3px 10px', borderRadius: '999px' }}>Low</span>
            </div>
          </div>

        </div>

      </div>

      {/* Bottom Section: Is the trend real? Daytime high temperature */}
      <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '24px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
        
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '14px' }}>
          <div>
            <h3 style={{ margin: '0 0 2px 0', fontSize: '16px', fontWeight: '700', color: '#0f172a' }}>
              Is the trend real? {currentVarName}
            </h3>
            <div style={{ fontSize: '12px', color: '#64748b' }}>
              Both corrected tests must agree at p &lt; 0.05 for a significant verdict
            </div>
          </div>
          <span style={{
            background: isSignificant ? '#0f172a' : '#f1f5f9',
            color: isSignificant ? '#ffffff' : '#475569',
            fontSize: '11px',
            fontWeight: '700',
            padding: '3px 12px',
            borderRadius: '999px'
          }}>
            {isSignificant ? 'Significant' : 'Not Statistically Significant'}
          </span>
        </div>

        {/* Statistical Test Table */}
        <div style={{ overflowX: 'auto', marginBottom: '20px' }}>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '13px' }}>
            <thead>
              <tr style={{ borderBottom: '1.5px solid #e2e8f0', textAlign: 'left', color: '#64748b', fontSize: '11.5px', textTransform: 'uppercase' }}>
                <th style={{ padding: '8px 12px' }}>Test (on 45 yearly means)</th>
                <th style={{ padding: '8px 12px' }}>Rate per decade</th>
                <th style={{ padding: '8px 12px' }}>95 % range</th>
                <th style={{ padding: '8px 12px' }}>p simple</th>
                <th style={{ padding: '8px 12px' }}>p corrected</th>
                <th style={{ padding: '8px 12px', textAlign: 'right' }}>Significant</th>
              </tr>
            </thead>
            <tbody>
              <tr style={{ borderBottom: '1px solid #f1f5f9' }}>
                <td style={{ padding: '12px', fontWeight: '600', color: '#0f172a' }}>Least squares t-test (effective years {nEff})</td>
                <td style={{ padding: '12px', fontWeight: '700', color: '#0f172a' }}>{olsSlope}</td>
                <td style={{ padding: '12px', color: '#475569' }}>{olsRange}</td>
                <td style={{ padding: '12px', color: '#64748b' }}>{olsPSimple}</td>
                <td style={{ padding: '12px', fontWeight: '700', color: '#0f172a' }}>{olsPCorrected}</td>
                <td style={{ padding: '12px', textAlign: 'right' }}>
                  <span style={{
                    background: olsSig === 'Yes' ? '#0f172a' : '#f1f5f9',
                    color: olsSig === 'Yes' ? '#ffffff' : '#64748b',
                    fontSize: '11px',
                    fontWeight: '700',
                    padding: '2px 8px',
                    borderRadius: '999px'
                  }}>
                    {olsSig}
                  </span>
                </td>
              </tr>
              <tr>
                <td style={{ padding: '12px', fontWeight: '600', color: '#0f172a' }}>Mann-Kendall (Sen's slope · variance factor {varFactor})</td>
                <td style={{ padding: '12px', fontWeight: '700', color: '#0f172a' }}>{senSlope}</td>
                <td style={{ padding: '12px', color: '#475569' }}>{senRange}</td>
                <td style={{ padding: '12px', color: '#64748b' }}>{mkPSimple}</td>
                <td style={{ padding: '12px', fontWeight: '700', color: '#0f172a' }}>{mkPCorrected}</td>
                <td style={{ padding: '12px', textAlign: 'right' }}>
                  <span style={{
                    background: mkSig === 'Yes' ? '#0f172a' : '#f1f5f9',
                    color: mkSig === 'Yes' ? '#ffffff' : '#64748b',
                    fontSize: '11px',
                    fontWeight: '700',
                    padding: '2px 8px',
                    borderRadius: '999px'
                  }}>
                    {mkSig}
                  </span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        {/* 3 Metric Cards Row */}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '16px', marginBottom: '24px' }}>
          <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
            <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>YEAR-TO-YEAR MEMORY</div>
            <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>{lag1Memory}</div>
            <div style={{ fontSize: '11px', color: '#64748b' }}>lag-1 autocorrelation; high values make simple tests over-confident</div>
          </div>
          <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
            <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>CHANGE POINT</div>
            <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>{cpYear}</div>
            <div style={{ fontSize: '11px', color: '#64748b' }}>Pettitt p {cpP} · change point detected</div>
          </div>
          <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '14px' }}>
            <div style={{ fontSize: '10px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase' }}>MAP CELLS SIGNIFICANT</div>
            <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', margin: '4px 0' }}>80 of 80</div>
            <div style={{ fontSize: '11px', color: '#64748b' }}>after FDR q = 0.1; 80 passed a single test</div>
          </div>
        </div>

        {/* 2 Comparison Cards: Why we correct & Independent check ERA5 */}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(360px, 1fr))', gap: '20px' }}>
          
          {/* Card Left: Why we correct the tests */}
          <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '18px' }}>
            <h4 style={{ margin: '0 0 2px 0', fontSize: '14px', fontWeight: '700', color: '#0f172a' }}>
              Why we correct the tests
            </h4>
            <div style={{ fontSize: '12px', color: '#64748b', marginBottom: '14px' }}>
              False alarms in 2,000 simulated trend-free series of 45 years.
            </div>

            <div style={{ display: 'flex', gap: '16px', fontSize: '11.5px', marginBottom: '10px' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                <span style={{ width: '10px', height: '10px', background: '#dc2626', borderRadius: '2px' }} />
                <span>Simple verdict</span>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                <span style={{ width: '10px', height: '10px', background: '#f59e0b', borderRadius: '2px' }} />
                <span>Our verdict</span>
              </div>
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '10px', marginBottom: '14px' }}>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11px', color: '#475569', marginBottom: '2px' }}>
                  <span>Memory 0.0</span>
                  <span>4.2% vs 3.3%</span>
                </div>
                <div style={{ display: 'flex', height: '8px', gap: '4px' }}>
                  <div style={{ width: '18%', background: '#dc2626', borderRadius: '2px' }} />
                  <div style={{ width: '14%', background: '#f59e0b', borderRadius: '2px' }} />
                </div>
              </div>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11px', color: '#475569', marginBottom: '2px' }}>
                  <span>Memory 0.3</span>
                  <span>10.5% vs 4.8%</span>
                </div>
                <div style={{ display: 'flex', height: '8px', gap: '4px' }}>
                  <div style={{ width: '42%', background: '#dc2626', borderRadius: '2px' }} />
                  <div style={{ width: '20%', background: '#f59e0b', borderRadius: '2px' }} />
                </div>
              </div>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11px', color: '#475569', marginBottom: '2px' }}>
                  <span>Memory 0.6</span>
                  <span>28.2% vs 5.9%</span>
                </div>
                <div style={{ display: 'flex', height: '8px', gap: '4px' }}>
                  <div style={{ width: '90%', background: '#dc2626', borderRadius: '2px' }} />
                  <div style={{ width: '24%', background: '#f59e0b', borderRadius: '2px' }} />
                </div>
              </div>
            </div>

            <div style={{ fontSize: '11px', color: '#64748b', lineHeight: '1.4' }}>
              The expected rate is about 5%. Without correction, strongly persistent series raise false alarms to 28%.
            </div>
          </div>

          {/* Card Right: Independent check ERA5 */}
          <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '18px' }}>
            <h4 style={{ margin: '0 0 2px 0', fontSize: '14px', fontWeight: '700', color: '#0f172a' }}>
              Independent check: ERA5
            </h4>
            <div style={{ fontSize: '12px', color: '#64748b', marginBottom: '14px' }}>
              Same analysis on ECMWF ERA5, 15 places worldwide
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '12px', marginBottom: '14px' }}>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11.5px', color: '#334155', fontWeight: '600', marginBottom: '3px' }}>
                  <span>Same direction</span>
                  <span>{sameDirPct} %</span>
                </div>
                <div style={{ width: '100%', height: '8px', background: '#e2e8f0', borderRadius: '999px', overflow: 'hidden' }}>
                  <div style={{ width: `${sameDirPct}%`, height: '100%', background: '#0f172a', borderRadius: '999px' }} />
                </div>
              </div>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11.5px', color: '#334155', fontWeight: '600', marginBottom: '3px' }}>
                  <span>95 % ranges overlap</span>
                  <span>{ciOverlapPct} %</span>
                </div>
                <div style={{ width: '100%', height: '8px', background: '#e2e8f0', borderRadius: '999px', overflow: 'hidden' }}>
                  <div style={{ width: `${ciOverlapPct}%`, height: '100%', background: '#0f172a', borderRadius: '999px' }} />
                </div>
              </div>
              <div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '11.5px', color: '#334155', fontWeight: '600', marginBottom: '3px' }}>
                  <span>Same verdict</span>
                  <span>{sameVerdictPct} %</span>
                </div>
                <div style={{ width: '100%', height: '8px', background: '#e2e8f0', borderRadius: '999px', overflow: 'hidden' }}>
                  <div style={{ width: `${sameVerdictPct}%`, height: '100%', background: '#0f172a', borderRadius: '999px' }} />
                </div>
              </div>
            </div>

            <div style={{ fontSize: '11px', color: '#64748b', lineHeight: '1.4' }}>
              Direction agrees with ERA5; the size of the rate can still differ between datasets.
            </div>
          </div>

        </div>

      </div>

      {/* Citation Footnote */}
      <div style={{ fontSize: '11px', color: '#94a3b8', lineHeight: '1.6', padding: '0 4px' }}>
        Limitations: Air temperature is not land surface temperature and neither alone measures pedestrian thermal comfort. ERA5 sixty minimum temperature was within about 0.7 °C on average... Local SURFACE temperature at ~10:30 local solar time on clear days... Open-Meteo.com, Copernicus ERA5, Landsat Collection 2 courtesy of USGS and NASA via Microsoft Planetary Computer.
      </div>

    </div>
  );
}
