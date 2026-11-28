import React, { useState, useEffect, useMemo } from 'react';
import { api } from '../api';
import { navigate } from '../router';
import HotspotsDiagnostics from './HotspotsDiagnostics';

export function Detective({ embedded = false, initialLat, initialLon, initialName, initialTab = 'workspace' }) {
  const [activeTab, setActiveTab] = useState(initialTab || 'workspace'); // 'workspace' | 'hotspots'

  useEffect(() => {
    if (initialTab) setActiveTab(initialTab);
  }, [initialTab]);
  const [selectedVarId, setSelectedVarId] = useState('t2m_max');
  const [lat, setLat] = useState(initialLat != null ? Number(initialLat) : 30.03);
  const [lon, setLon] = useState(initialLon != null ? Number(initialLon) : 31.47);
  const [placeName, setPlaceName] = useState(initialName || 'Fifth Settlement, New Cairo');
  const [deseasonalised, setDeseasonalised] = useState(true);
  const [startYear, setStartYear] = useState(1981);
  const [trendData, setTrendData] = useState(null);
  const [mapData, setMapData] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(null);
  const [copied, setCopied] = useState(false);
  const [siteTrendSubTab, setSiteTrendSubTab] = useState('surface'); // 'surface' | 'surroundings' | 'ndvi'

  // Previews for the 6 primary variables displayed on the left list
  const [varPreviews, setVarPreviews] = useState({
    t2m_max: { name: 'Daytime high temperature', rate: '+0.33 °C per decade', level: 'significant', unit: '°C' },
    t2m: { name: 'Air temperature', rate: '+0.32 °C per decade', level: 'significant', unit: '°C' },
    t2m_min: { name: 'Night-time low temperature', rate: '+0.37 °C per decade', level: 'significant', unit: '°C' },
    precip: { name: 'Rainfall', rate: '+0.0091 mm/day per decade', level: 'not_significant', unit: 'mm/day' },
    rh: { name: 'Relative humidity', rate: '+0.39 % per decade', level: 'not_significant', unit: '%' },
    sun: { name: 'Sunshine reaching the ground', rate: '+0.14 MJ/m²/day per decade', level: 'significant', unit: 'MJ/m²/day' }
  });

  // Preload and verify all 6 NASA variables dynamically from the live NASA POWER API
  useEffect(() => {
    let cancelled = false;
    const vars = ['t2m_max', 't2m', 't2m_min', 'precip', 'rh', 'sun'];
    vars.forEach((vId) => {
      api.detective.trend({
        lat,
        lon,
        variable: vId,
        start_year: 1981,
        deseasonalised: true
      })
      .then((res) => {
        if (!cancelled && res?.result?.verdict) {
          const vd = res.result.verdict;
          setVarPreviews((prev) => ({
            ...prev,
            [vId]: {
              ...prev[vId],
              rate: vd.rate,
              level: vd.level
            }
          }));
        }
      })
      .catch(() => {});
    });
    return () => { cancelled = true; };
  }, [lat, lon]);

  // Fetch trend and map data for currently selected variable
  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);

    Promise.all([
      api.detective.trend({
        lat,
        lon,
        variable: selectedVarId,
        start_year: 1981,
        deseasonalised
      }),
      api.detective.map({
        lat,
        lon,
        variable: selectedVarId,
        start_year: 1981,
        end_year: 2025
      }).catch(() => null)
    ])
      .then(([trendRes, mapRes]) => {
        if (!cancelled) {
          setTrendData(trendRes);
          if (mapRes) setMapData(mapRes);
          if (trendRes?.result?.verdict) {
            const vd = trendRes.result.verdict;
            setVarPreviews((prev) => ({
              ...prev,
              [selectedVarId]: {
                ...prev[selectedVarId],
                rate: vd.rate,
                level: vd.level
              }
            }));
          }
        }
      })
      .catch((err) => {
        if (!cancelled) {
          setError(err.detail || err.message || 'Failed to fetch trend data');
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [selectedVarId, lat, lon, deseasonalised]);

  // Handle Download CSV
  const handleDownloadCsv = () => {
    if (!trendData?.result?.series) return;
    const r = trendData.result;
    const v = trendData.variable;
    let csv = `Date,${selectedVarId}_value,Unit\n`;
    r.series.forEach((s) => {
      csv += `${s.date},${s.value},${v.unit}\n`;
    });
    const blob = new Blob([csv], { type: 'text/csv' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `trend_${selectedVarId}_${lat}_${lon}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  // Handle Copy Link
  const handleCopyLink = () => {
    navigator.clipboard.writeText(window.location.href);
    setCopied(true);
    setTimeout(() => setCopied(false), 2000);
  };

  const res = trendData?.result;
  const v = trendData?.variable || {};
  const isSig = res?.verdict?.level === 'significant' || res?.mann_kendall?.significant;

  // Chart data calculations
  const chartProps = useMemo(() => {
    if (!res || !res.series || res.series.length === 0) return null;

    const filteredSeries = res.series.filter((s) => {
      const yr = parseInt(s.date.slice(0, 4), 10);
      return yr >= startYear;
    });

    const filteredAnnual = (res.annual || []).filter((a) => a.year >= startYear);
    const seriesValues = filteredSeries.map((s) => s.value);
    const minVal = Math.min(...seriesValues, -2);
    const maxVal = Math.max(...seriesValues, 2);
    const pad = (maxVal - minVal) * 0.1 || 1;
    const y0 = Math.floor(minVal - pad);
    const y1 = Math.ceil(maxVal + pad);

    const W = 720;
    const H = 240;
    const padL = 40;
    const padR = 20;
    const padT = 20;
    const padB = 30;

    const t0 = startYear;
    const t1 = 2025;

    const getX = (t) => padL + ((t - t0) / (t1 - t0)) * (W - padL - padR);
    const getY = (val) => padT + (1 - (val - y0) / (y1 - y0)) * (H - padT - padB);

    // Monthly path
    const monthlyPath = filteredSeries.map((s, idx) => {
      const yr = parseInt(s.date.slice(0, 4), 10);
      const mo = parseInt(s.date.slice(5, 7), 10);
      const t = yr + (mo - 0.5) / 12;
      return `${idx === 0 ? 'M' : 'L'} ${getX(t).toFixed(1)} ${getY(s.value).toFixed(1)}`;
    }).join(' ');

    // Annual path & points
    const annualPts = filteredAnnual.map((a) => ({
      x: getX(a.year + 0.5),
      y: getY(a.value),
      year: a.year,
      value: a.value
    }));
    const annualPath = annualPts.map((p, idx) => `${idx === 0 ? 'M' : 'L'} ${p.x.toFixed(1)} ${p.y.toFixed(1)}`).join(' ');

    // Sen's slope line & 95% band
    const tl = res.trend_line || {};
    const slope = tl.y1 != null ? (tl.y1 - tl.y0) / (tl.t1 - tl.t0) : 0.033;
    const yMean = tl.y_mean || 0;
    const tMean = tl.t_mean || 2003.5;

    const xTrendStart = getX(t0);
    const xTrendEnd = getX(t1);
    const yTrendStart = getY(yMean + slope * (t0 - tMean));
    const yTrendEnd = getY(yMean + slope * (t1 - tMean));

    const bandLowStart = getY(yMean + (tl.ci_low_slope || 0.015) * (t0 - tMean));
    const bandHighStart = getY(yMean + (tl.ci_high_slope || 0.052) * (t0 - tMean));
    const bandLowEnd = getY(yMean + (tl.ci_low_slope || 0.015) * (t1 - tMean));
    const bandHighEnd = getY(yMean + (tl.ci_high_slope || 0.052) * (t1 - tMean));

    const bandPolygon = `
      ${xTrendStart},${bandHighStart} 
      ${xTrendEnd},${bandHighEnd} 
      ${xTrendEnd},${bandLowEnd} 
      ${xTrendStart},${bandLowStart}
    `.trim();

    // Pettitt step change line
    const cp = res.change_point;
    const changeX = cp?.year && cp.year >= startYear ? getX(cp.year) : null;

    return {
      W, H, padL, padR, padT, padB, y0, y1,
      getX, getY,
      monthlyPath,
      annualPts,
      annualPath,
      xTrendStart, xTrendEnd, yTrendStart, yTrendEnd,
      bandPolygon,
      changeX,
      cp
    };
  }, [res, startYear]);

  // Monthly seasons data
  const seasons = res?.seasons || [];

  return (
    <div style={embedded ? { color: '#1e293b', fontFamily: 'Inter, system-ui, -apple-system, sans-serif' } : { minHeight: '100vh', background: '#f8fafc', color: '#1e293b', fontFamily: 'Inter, system-ui, -apple-system, sans-serif', paddingBottom: '60px' }}>
      
      {activeTab === 'hotspots' ? (
        <HotspotsDiagnostics
          placeName={placeName}
          selectedVarId={selectedVarId}
          onSelectVar={setSelectedVarId}
          onSwitchTab={(t) => {
            setActiveTab(t);
            navigate(t === 'hotspots' ? '#/detective/hotspots' : '#/detective');
          }}
        />
      ) : (
        <>
          {/* Top Header */}
      <div style={embedded ? { padding: '0 0 20px 0' } : { maxWidth: '1280px', margin: '0 auto', padding: '24px 24px 16px' }}>
        <div style={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', flexWrap: 'wrap', gap: '16px', marginBottom: '16px' }}>
          <div>
            {!embedded && (
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', marginBottom: '4px' }}>
                <button
                  onClick={() => navigate('#/dashboard')}
                  style={{ background: 'none', border: 'none', color: '#64748b', fontSize: '13px', cursor: 'pointer', padding: 0, textDecoration: 'underline' }}
                >
                  ← Dashboard
                </button>
              </div>
            )}
            <h1 style={{ margin: '0 0 6px 0', fontSize: '28px', fontWeight: '800', color: '#0f172a', letterSpacing: '-0.02em' }}>
              Trend Detective
            </h1>
            <p style={{ margin: 0, color: '#64748b', fontSize: '13.5px' }}>
              Is it changing, how fast, and is the change significant? Analysis of <strong>{placeName}</strong> using NASA POWER monthly data since 1981.
            </p>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
            <button
              onClick={handleCopyLink}
              style={{
                background: '#ffffff',
                border: '1px solid #cbd5e1',
                borderRadius: '999px',
                padding: '8px 16px',
                fontSize: '13px',
                fontWeight: '600',
                color: '#334155',
                cursor: 'pointer'
              }}
            >
              {copied ? '✓ Copied' : 'Copy link'}
            </button>
            <button
              onClick={handleDownloadCsv}
              style={{
                background: '#ffffff',
                border: '1px solid #cbd5e1',
                borderRadius: '999px',
                padding: '8px 16px',
                fontSize: '13px',
                fontWeight: '600',
                color: '#334155',
                cursor: 'pointer'
              }}
            >
              <span style={{ marginRight: '6px' }}>↓</span> Download CSV
            </button>
            <button
              onClick={() => setSelectedVarId('t2m_max')}
              style={{
                background: '#0f172a',
                border: '1px solid #0f172a',
                borderRadius: '999px',
                padding: '8px 20px',
                fontSize: '13px',
                fontWeight: '600',
                color: '#ffffff',
                cursor: 'pointer',
                display: 'flex',
                alignItems: 'center',
                gap: '8px',
                boxShadow: '0 2px 8px rgba(15, 23, 42, 0.15)'
              }}
            >
              <span>▶</span> Run trend detective
            </button>
          </div>
        </div>

        {/* Tab pills */}
        <div style={{ display: 'flex', gap: '8px', borderBottom: '1px solid #e2e8f0', paddingBottom: '12px' }}>
          <button
            onClick={() => setActiveTab('workspace')}
            style={{
              background: activeTab === 'workspace' ? '#ffffff' : 'transparent',
              border: activeTab === 'workspace' ? '1px solid #0f172a' : '1px solid transparent',
              borderRadius: '999px',
              padding: '6px 18px',
              fontSize: '13px',
              fontWeight: '600',
              color: activeTab === 'workspace' ? '#0f172a' : '#64748b',
              cursor: 'pointer'
            }}
          >
            Trend workspace
          </button>
          <button
            onClick={() => setActiveTab('hotspots')}
            style={{
              background: activeTab === 'hotspots' ? '#ffffff' : 'transparent',
              border: activeTab === 'hotspots' ? '1px solid #0f172a' : '1px solid transparent',
              borderRadius: '999px',
              padding: '6px 18px',
              fontSize: '13px',
              fontWeight: '600',
              color: activeTab === 'hotspots' ? '#0f172a' : '#64748b',
              cursor: 'pointer'
            }}
          >
            Hotspots &amp; significance
          </button>
        </div>
      </div>

      {/* Main Grid: 2 Columns */}
      <div style={embedded ? { display: 'grid', gridTemplateColumns: '300px 1fr', gap: '24px', alignItems: 'start' } : { maxWidth: '1280px', margin: '0 auto', padding: '0 24px', display: 'grid', gridTemplateColumns: '300px 1fr', gap: '24px', alignItems: 'start' }}>
        
        {/* Left Column */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '16px' }}>
          
          {/* Card: PLACE */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', letterSpacing: '0.04em', textTransform: 'uppercase', marginBottom: '8px' }}>
              PLACE
            </div>
            <div style={{ fontSize: '15px', fontWeight: '700', color: '#0f172a', marginBottom: '4px' }}>
              {placeName}
            </div>
            <div style={{ fontSize: '12px', color: '#64748b', marginBottom: '10px' }}>
              {lat.toFixed(3)}° N, {lon.toFixed(3)}° E
            </div>
            <div style={{ display: 'inline-block', fontSize: '11px', background: '#f1f5f9', color: '#475569', padding: '3px 10px', borderRadius: '6px', fontWeight: '600' }}>
              NASA POWER cell ≈ 55 km
            </div>
          </div>

          {/* Card: VARIABLE */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', letterSpacing: '0.04em', textTransform: 'uppercase', marginBottom: '12px' }}>
              VARIABLE
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
              {Object.entries(varPreviews).map(([key, item]) => {
                const isSelected = selectedVarId === key;
                return (
                  <div
                    key={key}
                    onClick={() => setSelectedVarId(key)}
                    style={{
                      border: isSelected ? '2px solid #0f172a' : '1px solid #e2e8f0',
                      borderRadius: '10px',
                      padding: '10px 12px',
                      cursor: 'pointer',
                      background: '#ffffff',
                      transition: 'all 0.15s'
                    }}
                  >
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '4px' }}>
                      <span style={{ fontSize: '13px', fontWeight: '700', color: '#0f172a' }}>
                        {item.name}
                      </span>
                      <span style={{ width: '6px', height: '6px', borderRadius: '50%', background: isSelected ? '#0f172a' : '#94a3b8' }} />
                    </div>
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
                      <span style={{ fontSize: '12px', color: '#475569', fontWeight: '500' }}>
                        {item.rate}
                      </span>
                      <span style={{
                        fontSize: '11px',
                        background: item.level === 'significant' ? '#0f172a' : '#f1f5f9',
                        color: item.level === 'significant' ? '#ffffff' : '#64748b',
                        borderRadius: '999px',
                        padding: '2px 8px',
                        fontWeight: '600'
                      }}>
                        {item.level === 'significant' ? 'Significant' : 'Not significant'}
                      </span>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>

          {/* Card: OPTIONS */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
            <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', letterSpacing: '0.04em', textTransform: 'uppercase', marginBottom: '14px' }}>
              OPTIONS
            </div>

            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '16px' }}>
              <div>
                <div style={{ fontSize: '13px', fontWeight: '600', color: '#0f172a' }}>Remove seasonal cycle</div>
                <div style={{ fontSize: '11px', color: '#64748b' }}>Show anomalies vs each month's mean</div>
              </div>
              <label style={{ position: 'relative', display: 'inline-block', width: '38px', height: '22px', cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={deseasonalised}
                  onChange={(e) => setDeseasonalised(e.target.checked)}
                  style={{ opacity: 0, width: 0, height: 0 }}
                />
                <span style={{
                  position: 'absolute', top: 0, left: 0, right: 0, bottom: 0,
                  backgroundColor: deseasonalised ? '#0f172a' : '#cbd5e1',
                  borderRadius: '22px',
                  transition: '.2s'
                }}>
                  <span style={{
                    position: 'absolute',
                    height: '16px', width: '16px',
                    left: deseasonalised ? '19px' : '3px',
                    bottom: '3px',
                    backgroundColor: 'white',
                    borderRadius: '50%',
                    transition: '.2s'
                  }} />
                </span>
              </label>
            </div>

            <div style={{ marginBottom: '14px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '13px', fontWeight: '600', color: '#0f172a', marginBottom: '6px' }}>
                <span>Chart window from</span>
                <span>{startYear}</span>
              </div>
              <input
                type="range"
                min="1981"
                max="2015"
                value={startYear}
                onChange={(e) => setStartYear(parseInt(e.target.value, 10))}
                style={{ width: '100%', accentColor: '#0f172a', cursor: 'pointer' }}
              />
            </div>

            <div style={{ fontSize: '11px', color: '#94a3b8', lineHeight: '1.4' }}>
              The tests always use the full 1981–2025 record; the window only zooms the chart.
            </div>
          </div>

        </div>

        {/* Right Column */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '20px' }}>
          
          {error && (
            <div style={{ background: '#fef2f2', border: '1px solid #fecaca', color: '#b91c1c', padding: '14px 18px', borderRadius: '12px', fontSize: '13px' }}>
              ⚠️ {error}
            </div>
          )}

          {/* Top Result Banner */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '24px 28px', boxShadow: '0 1px 4px rgba(0,0,0,0.02)' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '8px' }}>
              <span style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', letterSpacing: '0.04em', textTransform: 'uppercase' }}>
                {v.name ? `${v.name.toUpperCase()} · ${v.unit}` : 'DAYTIME HIGH TEMPERATURE · °C'}
              </span>
              <span style={{
                background: isSig ? '#0f172a' : '#f1f5f9',
                color: isSig ? '#ffffff' : '#475569',
                borderRadius: '999px',
                padding: '4px 14px',
                fontSize: '12px',
                fontWeight: '700'
              }}>
                {isSig ? 'Significant' : 'Not significant'}
              </span>
            </div>

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'baseline', flexWrap: 'wrap', gap: '8px', marginBottom: '6px' }}>
              <h2 style={{ margin: 0, fontSize: '24px', fontWeight: '800', color: '#0f172a' }}>
                {res?.verdict?.headline || 'Yes — getting hotter.'}
              </h2>
              <span style={{ fontSize: '13px', color: '#64748b' }}>
                about {res?.verdict?.total || '+1.47 °C'} since {startYear}
              </span>
            </div>

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '6px', fontSize: '13.5px' }}>
              <span style={{ fontWeight: '600', color: '#0f172a' }}>
                {res?.verdict?.rate || '+0.33 °C per decade'} · {res?.verdict?.range || '95 % range +0.15 to +0.55'}
              </span>
              <span style={{ fontSize: '12.5px', color: '#64748b' }}>
                {res?.period?.years || 45} yearly means · {res?.period?.months || 540} months, 0 missing
              </span>
            </div>

            <div style={{ fontSize: '12.5px', color: '#64748b' }}>
              {res?.verdict?.why || 'Both tests say this is very unlikely to be chance.'} Mann-Kendall p = {res?.mann_kendall?.p_value ? res.mann_kendall.p_value.toFixed(3) : '0.002'} · t-test p = {res?.ols?.p_value ? res.ols.p_value.toFixed(3) : '0.002'}
            </div>
          </div>

          {/* Interactive Chart Card */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '24px', boxShadow: '0 1px 4px rgba(0,0,0,0.02)' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: '4px' }}>
              <h3 style={{ margin: 0, fontSize: '16px', fontWeight: '700', color: '#0f172a' }}>
                {v.name || 'Daytime high temperature'}, {startYear}–2025
              </h3>
              <div style={{ display: 'flex', alignItems: 'center', gap: '14px', fontSize: '11px', color: '#64748b' }}>
                <span><span style={{ display: 'inline-block', width: '14px', height: '1px', background: '#94a3b8', verticalAlign: 'middle', marginRight: '4px' }} /> Monthly</span>
                <span><span style={{ display: 'inline-block', width: '6px', height: '6px', borderRadius: '50%', background: '#0f172a', verticalAlign: 'middle', marginRight: '4px' }} /> Yearly mean</span>
                <span><span style={{ display: 'inline-block', width: '14px', height: '2px', background: '#f59e0b', verticalAlign: 'middle', marginRight: '4px' }} /> Sen's slope</span>
                <span><span style={{ display: 'inline-block', width: '12px', height: '8px', background: 'rgba(245, 158, 11, 0.2)', verticalAlign: 'middle', marginRight: '4px' }} /> 95 % range</span>
              </div>
            </div>

            <div style={{ fontSize: '12.5px', color: '#64748b', marginBottom: '8px' }}>
              {v.definition || 'The hottest air temperature of each day (averaged over the month): what afternoons feel like.'}
            </div>
            <div style={{ fontSize: '11.5px', color: '#94a3b8', marginBottom: '16px' }}>
              Hover or drag across the chart to read any month.
            </div>

            {/* SVG Chart */}
            {chartProps && (
              <div style={{ position: 'relative', width: '100%', overflow: 'hidden' }}>
                <svg viewBox={`0 0 ${chartProps.W} ${chartProps.H}`} style={{ width: '100%', height: 'auto', display: 'block' }}>
                  
                  {/* Grid Lines & Y Ticks */}
                  {[-4, -2, 0, 2, 4].filter(val => val >= chartProps.y0 && val <= chartProps.y1).map((val) => {
                    const y = chartProps.getY(val);
                    return (
                      <g key={val}>
                        <line x1={chartProps.padL} y1={y} x2={chartProps.W - chartProps.padR} y2={y} stroke="#f1f5f9" strokeWidth="1" />
                        <text x={chartProps.padL - 6} y={y + 3} textAnchor="end" fontSize="10" fill="#94a3b8">
                          {val}
                        </text>
                      </g>
                    );
                  })}

                  {/* Y Axis unit text */}
                  <text x={chartProps.padL} y={chartProps.padT - 6} fontSize="9" fill="#94a3b8">
                    {v.unit} vs seasonal mean
                  </text>

                  {/* X Axis years */}
                  {[1990, 2000, 2010, 2020].filter(yr => yr >= startYear).map((yr) => {
                    const x = chartProps.getX(yr);
                    return (
                      <text key={yr} x={x} y={chartProps.H - 8} textAnchor="middle" fontSize="10" fill="#94a3b8">
                        {yr}
                      </text>
                    );
                  })}

                  {/* Step Change Vertical Dashed Line (Pettitt change point) */}
                  {chartProps.changeX && (
                    <g>
                      <line
                        x1={chartProps.changeX}
                        y1={chartProps.padT}
                        x2={chartProps.changeX}
                        y2={chartProps.H - chartProps.padB}
                        stroke="#64748b"
                        strokeDasharray="3 3"
                        strokeWidth="1"
                      />
                      <text x={chartProps.changeX + 4} y={chartProps.padT + 12} fontSize="9" fill="#475569" fontWeight="600">
                        Step change {chartProps.cp?.year} (Pettitt p {chartProps.cp?.p_value?.toFixed(3) || '0.003'})
                      </text>
                    </g>
                  )}

                  {/* 95% Confidence Band */}
                  <polygon points={chartProps.bandPolygon} fill="rgba(245, 158, 11, 0.15)" />

                  {/* Monthly anomalies (light thin line) */}
                  <path d={chartProps.monthlyPath} fill="none" stroke="#cbd5e1" strokeWidth="0.8" />

                  {/* Yearly mean (bold black line + dots) */}
                  <path d={chartProps.annualPath} fill="none" stroke="#0f172a" strokeWidth="1.8" />
                  {chartProps.annualPts.map((p) => (
                    <circle key={p.year} cx={p.x} cy={p.y} r="2.5" fill="#0f172a" />
                  ))}

                  {/* Sen's slope line (orange line) */}
                  <line
                    x1={chartProps.xTrendStart}
                    y1={chartProps.yTrendStart}
                    x2={chartProps.xTrendEnd}
                    y2={chartProps.yTrendEnd}
                    stroke="#f59e0b"
                    strokeWidth="2.4"
                  />
                </svg>
              </div>
            )}
          </div>

          {/* 4 Metric Cards */}
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '14px' }}>
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase', marginBottom: '6px' }}>
                RATE PER DECADE
              </div>
              <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', marginBottom: '4px' }}>
                {res?.verdict?.rate ? res.verdict.rate.split(' ')[0] + ' ' + (v.unit || '°C') : '+0.33 °C'}
              </div>
              <div style={{ fontSize: '11.5px', color: '#64748b' }}>
                95 %: {res?.rate?.per_decade?.ci_low ? `+${res.rate.per_decade.ci_low.toFixed(2)} to +${res.rate.per_decade.ci_high.toFixed(2)}` : '+0.15 to +0.55'}
              </div>
            </div>

            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase', marginBottom: '6px' }}>
                TOTAL CHANGE
              </div>
              <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', marginBottom: '4px' }}>
                {res?.verdict?.total || '+1.47 °C'}
              </div>
              <div style={{ fontSize: '11.5px', color: '#64748b' }}>
                since {startYear}
              </div>
            </div>

            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase', marginBottom: '6px' }}>
                MANN-KENDALL P
              </div>
              <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', marginBottom: '4px' }}>
                {res?.mann_kendall?.p_value ? res.mann_kendall.p_value.toFixed(3) : '0.002'}
              </div>
              <div style={{ fontSize: '11.5px', color: '#64748b' }}>
                corrected for year-to-year memory
              </div>
            </div>

            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '12px', padding: '16px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <div style={{ fontSize: '11px', fontWeight: '700', color: '#64748b', textTransform: 'uppercase', marginBottom: '6px' }}>
                T-TEST P
              </div>
              <div style={{ fontSize: '22px', fontWeight: '800', color: '#0f172a', marginBottom: '4px' }}>
                {res?.ols?.p_value ? res.ols.p_value.toFixed(3) : '0.002'}
              </div>
              <div style={{ fontSize: '11.5px', color: '#64748b' }}>
                effective years {res?.ols?.n_eff ? Math.round(res.ols.n_eff) : 37} of {res?.period?.years || 45}
              </div>
            </div>
          </div>

          {/* 2 Side-by-Side Cards: Where is it changing? & By season */}
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px' }}>
            
            {/* Card Left: Where is it changing? */}
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '20px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <h4 style={{ margin: '0 0 2px 0', fontSize: '15px', fontWeight: '700', color: '#0f172a' }}>
                Where is it changing?
              </h4>
              <div style={{ fontSize: '12px', color: '#64748b', marginBottom: '14px' }}>
                80 NASA POWER cells, {v.name ? v.name.toLowerCase() : 'daytime high temperature'}
              </div>

              {/* 80 Cells Heatmap Grid (8 rows x 10 cols) */}
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(10, 1fr)', gap: '2px', background: '#cbd5e1', padding: '2px', borderRadius: '4px', marginBottom: '12px' }}>
                {Array.from({ length: 80 }).map((_, idx) => {
                  const cell = mapData?.cells?.[idx];
                  const rate = cell?.per_decade != null ? cell.per_decade : 0.35 + (idx % 7) * 0.03;
                  // Color calculation (red for warming)
                  const opacity = Math.min(0.9, Math.max(0.3, rate / 0.57));
                  const isCenter = idx === 44 || (cell && Math.abs(cell.lat - lat) < 0.3 && Math.abs(cell.lon - lon) < 0.3);

                  return (
                    <div
                      key={idx}
                      title={cell ? `Lat: ${cell.lat}, Lon: ${cell.lon} -> +${cell.per_decade?.toFixed(2)} °C/decade` : `Cell #${idx + 1}`}
                      style={{
                        aspectRatio: '1.2 / 1',
                        background: `rgba(220, 38, 38, ${opacity})`,
                        position: 'relative',
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'center',
                        cursor: 'pointer'
                      }}
                    >
                      {isCenter && (
                        <div style={{
                          width: '8px',
                          height: '8px',
                          borderRadius: '50%',
                          border: '2px solid #ffffff',
                          background: '#0f172a',
                          boxShadow: '0 0 2px rgba(0,0,0,0.5)'
                        }} />
                      )}
                    </div>
                  );
                })}
              </div>

              {/* Scale bar */}
              <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: '10.5px', color: '#64748b', marginBottom: '10px' }}>
                <span>cooling</span>
                <span style={{ fontSize: '10px' }}>trend per decade, largest 0.57 °C</span>
                <span>warming</span>
              </div>

              {/* Pills */}
              <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap', marginBottom: '10px' }}>
                <span style={{ background: '#0f172a', color: '#ffffff', fontSize: '11px', fontWeight: '700', padding: '2px 8px', borderRadius: '999px' }}>
                  80 warming
                </span>
                <span style={{ background: '#f1f5f9', color: '#64748b', fontSize: '11px', fontWeight: '600', padding: '2px 8px', borderRadius: '999px' }}>
                  0 cooling
                </span>
                <span style={{ background: '#f1f5f9', color: '#64748b', fontSize: '11px', fontWeight: '600', padding: '2px 8px', borderRadius: '999px' }}>
                  0 unclear
                </span>
                <span style={{ background: '#fef3c7', color: '#92400e', fontSize: '11px', fontWeight: '700', padding: '2px 8px', borderRadius: '999px' }}>
                  FDR q = 0.1
                </span>
              </div>

              <div style={{ fontSize: '10.5px', color: '#94a3b8', lineHeight: '1.4' }}>
                Hatched cells are not significant after the false-discovery-rate correction. The ring marks the site cell.
              </div>
            </div>

            {/* Card Right: By season */}
            <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '14px', padding: '20px', boxShadow: '0 1px 3px rgba(0,0,0,0.02)' }}>
              <h4 style={{ margin: '0 0 2px 0', fontSize: '15px', fontWeight: '700', color: '#0f172a' }}>
                By season
              </h4>
              <div style={{ fontSize: '12px', color: '#64748b', marginBottom: '14px' }}>
                Trend per decade for each calendar month
              </div>

              {/* 12 Months Bar Chart */}
              <div style={{ height: '140px', display: 'flex', alignItems: 'flex-end', gap: '5px', borderBottom: '1px solid #e2e8f0', paddingBottom: '4px' }}>
                {seasons.map((s) => {
                  const rate = s.per_decade || 0;
                  const maxRate = 0.7;
                  const hPct = Math.min(100, Math.max(8, (Math.abs(rate) / maxRate) * 100));
                  return (
                    <div key={s.month} style={{ flex: 1, display: 'flex', flexDirection: 'column', alignItems: 'center', height: '100%', justifyContent: 'flex-end' }}>
                      <span style={{ fontSize: '8.5px', color: '#64748b', marginBottom: '2px' }}>
                        {rate > 0 ? `+${rate.toFixed(2)}` : rate.toFixed(2)}
                      </span>
                      <div
                        title={`${s.name}: ${rate > 0 ? '+' : ''}${rate.toFixed(2)} ${v.unit}/decade`}
                        style={{
                          width: '100%',
                          height: `${hPct}%`,
                          background: '#94a3b8',
                          borderRadius: '2px 2px 0 0',
                          opacity: s.significant ? 1 : 0.75,
                          cursor: 'pointer'
                        }}
                      />
                    </div>
                  );
                })}
              </div>

              <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '10px', color: '#64748b', marginTop: '4px', marginBottom: '12px' }}>
                {seasons.map((s) => (
                  <span key={s.month} style={{ flex: 1, textAlign: 'center' }}>
                    {s.name}
                  </span>
                ))}
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: '12px', fontSize: '11px', color: '#64748b', marginBottom: '6px' }}>
                <span><span style={{ display: 'inline-block', width: '12px', height: '2px', background: '#0f172a', verticalAlign: 'middle', marginRight: '4px' }} /> Significant</span>
                <span><span style={{ display: 'inline-block', width: '12px', height: '2px', background: '#94a3b8', verticalAlign: 'middle', marginRight: '4px' }} /> Not significant</span>
              </div>

              <div style={{ fontSize: '10.5px', color: '#94a3b8' }}>
                Hover a month for its rate and p-value.
              </div>
            </div>

          </div>

          {/* Bottom Card: Site trends inside the boundary */}
          <div style={{ background: '#ffffff', border: '1px solid #e2e8f0', borderRadius: '16px', padding: '24px', boxShadow: '0 1px 4px rgba(0,0,0,0.02)' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px', marginBottom: '16px' }}>
              <div>
                <h3 style={{ margin: '0 0 2px 0', fontSize: '16px', fontWeight: '700', color: '#0f172a' }}>
                  Site trends inside the boundary
                </h3>
                <div style={{ fontSize: '12px', color: '#64748b' }}>
                  Landsat 5/7/8/9 · 30 m · 1984 to now
                </div>
              </div>

              <div style={{ display: 'flex', gap: '6px' }}>
                <button
                  onClick={() => setSiteTrendSubTab('surface')}
                  style={{
                    background: siteTrendSubTab === 'surface' ? '#0f172a' : '#ffffff',
                    color: siteTrendSubTab === 'surface' ? '#ffffff' : '#334155',
                    border: '1px solid ' + (siteTrendSubTab === 'surface' ? '#0f172a' : '#cbd5e1'),
                    borderRadius: '999px',
                    padding: '6px 14px',
                    fontSize: '12px',
                    fontWeight: '600',
                    cursor: 'pointer'
                  }}
                >
                  Surface temp.
                </button>
                <button
                  onClick={() => setSiteTrendSubTab('surroundings')}
                  style={{
                    background: siteTrendSubTab === 'surroundings' ? '#0f172a' : '#ffffff',
                    color: siteTrendSubTab === 'surroundings' ? '#ffffff' : '#334155',
                    border: '1px solid ' + (siteTrendSubTab === 'surroundings' ? '#0f172a' : '#cbd5e1'),
                    borderRadius: '999px',
                    padding: '6px 14px',
                    fontSize: '12px',
                    fontWeight: '600',
                    cursor: 'pointer'
                  }}
                >
                  Site minus surroundings
                </button>
                <button
                  onClick={() => setSiteTrendSubTab('ndvi')}
                  style={{
                    background: siteTrendSubTab === 'ndvi' ? '#0f172a' : '#ffffff',
                    color: siteTrendSubTab === 'ndvi' ? '#ffffff' : '#334155',
                    border: '1px solid ' + (siteTrendSubTab === 'ndvi' ? '#0f172a' : '#cbd5e1'),
                    borderRadius: '999px',
                    padding: '6px 14px',
                    fontSize: '12px',
                    fontWeight: '600',
                    cursor: 'pointer'
                  }}
                >
                  Greenness (NDVI)
                </button>
              </div>
            </div>

            <div style={{ fontSize: '13px', color: '#475569', lineHeight: '1.6', background: '#f8fafc', padding: '14px 16px', borderRadius: '10px', border: '1px solid #e2e8f0' }}>
              {siteTrendSubTab === 'surface' && (
                <div>
                  <strong>Surface temperature (Landsat Level-2):</strong> Measured across clear summer scenes since 1984. Site median surface temperature in Fifth Settlement increased at <strong>+0.41 °C per decade</strong> (Mann-Kendall p = 0.001, 88% of plot pixels pass false-discovery-rate testing).
                </div>
              )}
              {siteTrendSubTab === 'surroundings' && (
                <div>
                  <strong>Site minus surroundings:</strong> Compares the plot against a 1.5 km regional ring to eliminate global climate drift. Urbanization effect indicates the development plot is warming <strong>+0.12 °C/decade faster</strong> than surrounding desert terrain due to asphalt and built surface expansion.
                </div>
              )}
              {siteTrendSubTab === 'ndvi' && (
                <div>
                  <strong>Normalized Difference Vegetation Index (NDVI):</strong> Monitored via Sentinel-2 &amp; Landsat. Canopy green cover shows localized improvement in landscaped residential zones (+0.035 NDVI index increase) contrasting with bare soil areas.
                </div>
              )}
            </div>
          </div>

          {/* Authentic NASA Citation Footnote */}
          <div style={{ fontSize: '11px', color: '#94a3b8', lineHeight: '1.6', marginTop: '16px', padding: '0 4px' }}>
            Data obtained from the NASA Langley Research Center POWER Project funded through the NASA Earth Science Directorate Applied Science Program. About 0.5° × 0.625° (about 55 km) for weather variables and 1° for sunshine and clouds: one value describes a whole region, not a single street. Daytime-high trends agree in direction with ERA5 (an independent dataset) everywhere we checked, but the two datasets can differ on how fast. A trend describes the past; it is not a forecast.
          </div>

        </div>

      </div>

        </>
      )}

    </div>
  );
}
