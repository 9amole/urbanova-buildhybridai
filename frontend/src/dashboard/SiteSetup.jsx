import { useMemo, useState } from 'react';
import SiteMap from './SiteMap';
import { api } from '../api';
import { navigate } from '../router';
import { boundaryOf, objectivesOf, projectHref, science, numberLabel } from './workflow';
import { boundaryLocation, singleCoordinate } from './siteLocation';

export default function SiteSetup({ project, remote, meta, act, reload, busy, setup = false }) {
  const site = project.site;
  const [form, setForm] = useState({ name: project.name, description: project.description || '',
    latitude: site?.latitude == null ? '' : String(site.latitude), longitude: site?.longitude == null ? '' : String(site.longitude),
    projectType: project.projectType || '', country: site?.country || '', city: site?.city || site?.address || '',
    boundary: site?.boundaryGeoJson || '', objectives: objectivesOf(project), syntheticData: project.syntheticData });
  const set = (key,value) => setForm(f => ({ ...f, [key]: value }));
  const boundary = useMemo(() => { try { return boundaryOf(form.boundary); } catch { return null; } }, [form.boundary]);
  const [boundaryError, setBoundaryError] = useState('');
  const [coordinateError, setCoordinateError] = useState('');
  const locationCheck=useMemo(()=>{
    if(!boundary)return null;
    try{return boundaryLocation(boundary,form.latitude,form.longitude);}catch(e){return {error:e.message};}
  },[boundary,form.latitude,form.longitude]);
  const coordinatePaste=(e,axis)=>{
    try{singleCoordinate(e.clipboardData.getData('text'),axis);setCoordinateError('');}
    catch(error){e.preventDefault();setCoordinateError(error.message);}
  };
  const objectiveLabels = {main_concerns:'Main concerns',surface_heat:'Surface heat',vegetation:'Vegetation',shade:'Shade',compare_alternatives:'Compare alternatives',planning_compliance:'Planning compliance',data_gaps:'Data gaps'};
  const save = async (connect = false, confirm = false) => {
    if (!form.name.trim()) throw new Error('Enter the project name.');
    const hasLat = form.latitude.trim() !== '', hasLon = form.longitude.trim() !== '';
    if (hasLat !== hasLon) throw new Error('Enter both latitude and longitude.');
    if (!hasLat && site?.latitude != null) throw new Error('Keep or update the saved site coordinates.');
    if (connect && !hasLat) throw new Error('Enter the site coordinates before connecting the AI service.');
    const geometry = boundaryOf(form.boundary);
    const lat=hasLat ? singleCoordinate(form.latitude,'Latitude') : null;
    const lon=hasLon ? singleCoordinate(form.longitude,'Longitude') : null;
    if(connect && geometry) {
      const check=boundaryLocation(geometry,form.latitude,form.longitude);
      if(check.blocked)throw new Error(`The site pin is approximately ${(check.distanceM/1000).toFixed(1)} km from the boundary. Enter Latitude and Longitude separately, or use "Place pin inside this boundary", then confirm the location.`);
    }
    const updated = await api.projects.update(project.id, { ...project, name: form.name, description: form.description,
      projectType: form.projectType || null, analysisObjective: JSON.stringify(form.objectives), syntheticData: form.syntheticData,
      site: hasLat ? { latitude: lat, longitude: lon, city: form.city, address: form.city,
        country: form.country, boundaryGeoJson: geometry ? JSON.stringify(geometry) : null, crs: 'EPSG:4326', areaM2: null } : null });
    let warnings=[];
    if (connect) {
      try {
        const linked = await api.request(`/api/projects/${project.id}/scientific/sync`, { method: 'POST', auth: true, timeoutMs: 120000 });
        warnings=linked.warnings || [];
        if (confirm) await science(`/projects/${linked.scientificProjectId}/confirm-location`, undefined, 'POST');
      } catch (e) { await reload(); throw new Error(`Project saved in the database. Analysis connection: ${e.message}`); }
    }
    await reload(updated);
    return { warnings };
  };
  return <>
    <div className="wf-setup-progress">{[['Project details', !!form.name], ['Locate', form.latitude !== '' && form.longitude !== ''], ['Site boundary', !!boundary], ['Upload design', false]].map(([title,done],i) =>
      <div key={title}><span className={done ? 'done' : ''}>{done ? '✓' : i+1}</span><div><b>{title}</b><small>{i === 3 ? 'Optional · add in Inputs' : done ? 'Entered' : 'To complete'}</small></div></div>)}</div>
    {remote?.project?.location_confirmed ? <p className="wf-message ok">Location confirmed. Analyses can run when their inputs are ready.</p> : <p className="wf-message">Confirm the site location before running analyses.</p>}
    <div className="wf-setup-grid">
      <section className="wf-panel"><header><div><h2>Location</h2><p>Enter coordinates or explicitly place the pin on the map.</p></div><small>02 / 04</small></header>
        <SiteMap latitude={form.latitude} longitude={form.longitude} boundary={boundary} basemap={meta?.basemap}
          onLocation={(lat,lon) => setForm(f => ({ ...f, latitude: lat.toFixed(6), longitude: lon.toFixed(6) }))}
          onBoundary={g => set('boundary', JSON.stringify(g, null, 2))} />
        <div className="wf-grid-2"><label>Latitude<input type="number" step="any" min="-90" max="90" value={form.latitude} onPaste={e=>coordinatePaste(e,'Latitude')} onChange={e => {set('latitude', e.target.value);setCoordinateError('');}} /></label>
          <label>Longitude<input type="number" step="any" min="-180" max="180" value={form.longitude} onPaste={e=>coordinatePaste(e,'Longitude')} onChange={e => {set('longitude', e.target.value);setCoordinateError('');}} /></label></div>
        <p className="wf-muted">One number per field. GeoJSON vertices use [longitude, latitude], the reverse of the fields above.</p>
        {coordinateError && <p className="wf-message error" role="alert">{coordinateError}</p>}
        {locationCheck?.error && <p className="wf-message error" role="alert">{locationCheck.error}</p>}
        {locationCheck && !locationCheck.error && <>
          <p className={`wf-message ${locationCheck.blocked?'error':locationCheck.distanceM===0?'ok':''}`} role={locationCheck.blocked?'alert':'status'}>
            {locationCheck.distanceM===0?'The site pin is inside the boundary.':locationCheck.distanceM==null?'Set the site pin to match this boundary.':`The pin is approximately ${(locationCheck.distanceM/1000).toFixed(1)} km outside the boundary. Check both coordinate fields.`}
            {` Boundary location: Latitude ${locationCheck.latitude.toFixed(6)}, Longitude ${locationCheck.longitude.toFixed(6)}.`}
          </p>
          <button type="button" disabled={busy} onClick={()=>{setForm(f=>({...f,latitude:locationCheck.latitude.toFixed(6),longitude:locationCheck.longitude.toFixed(6)}));setCoordinateError('');}}>Place pin inside this boundary</button>
          <p className="wf-muted">This changes the form only. Review the map, then Save & confirm location.</p>
        </>}
      </section>
      <section className="wf-panel"><header><div><h2>Project Details</h2><p>Saved with your project in the backend database.</p></div><small>01 / 04</small></header>
        <label>Project name *<input maxLength="160" value={form.name} onChange={e => set('name', e.target.value)} /></label>
        <div className="wf-grid-2"><label>Project type<select value={form.projectType} onChange={e => set('projectType',e.target.value)}><option value="">Choose a type…</option>{(meta?.project_types || []).map(t => <option key={t} value={t}>{t.replaceAll('_',' ')}</option>)}</select></label>
          <label>Country<input value={form.country} onChange={e => set('country',e.target.value)} /></label></div>
        <label>City or address<input value={form.city} onChange={e => set('city',e.target.value)} /></label>
        <label>Description<textarea maxLength="1800" value={form.description} onChange={e => set('description',e.target.value)} /></label>
        <fieldset><legend>Analysis objectives</legend><div className="wf-chips">{Object.entries(meta?.objectives || { main_concerns: 'Main concerns' }).map(([id,label]) => <label title={label} className={form.objectives.includes(id) ? 'selected' : ''} key={id}>
          <input type="checkbox" checked={form.objectives.includes(id)} onChange={e => set('objectives', e.target.checked ? [...form.objectives,id] : form.objectives.filter(v => v !== id))} />{objectiveLabels[id] || label}</label>)}</div></fieldset>
        <label className="wf-check"><input type="checkbox" checked={!!form.syntheticData} onChange={e => set('syntheticData',e.target.checked)} />This project uses synthetic or test data</label>
      </section>
      <section className="wf-panel"><header><div><h2>Site Boundary</h2><p>Draw a polygon above, import GeoJSON, or paste the boundary here.</p></div><small>03 / 04</small></header>
        <label>Import boundary GeoJSON<input type="file" accept=".geojson,.json" onChange={e => act(async () => {
          const f = e.target.files?.[0]; if (!f) return;
          const text = await f.text(); boundaryOf(text); set('boundary', text); setBoundaryError('');
        })} /></label>
        <label>Boundary GeoJSON<textarea rows="6" value={form.boundary} onChange={e => { set('boundary', e.target.value); setBoundaryError(''); }} onBlur={() => {
          try { boundaryOf(form.boundary); } catch (e) { setBoundaryError(e.message); }
        }} placeholder='{"type":"Polygon","coordinates":[…]}' /></label>
        {boundaryError && <p className="wf-message error">{boundaryError}</p>}
        <div className="wf-mini-stats"><div><small>BOUNDARY</small><b>{boundary ? boundary.type : 'Not entered'}</b></div><div><small>CRS</small><b>WGS 84 · EPSG:4326</b></div><div><small>SAVED AREA</small><b>{remote?.project?.site_area_m2 != null ? `${numberLabel(remote.project.site_area_m2)} m²` : 'Calculated after connection'}</b></div></div>
        <p className="wf-muted">The service validates the boundary and its distance from the pin. DXF design files belong in Inputs and require the drawing's EPSG code.</p>
      </section>
      <section className="wf-panel"><header><div><h2>Upload Design</h2><p>Optional · add the design package after confirming the site.</p></div><small>04 / 04</small></header>
        <div className="wf-upload-prompt"><b>Design, planning rules & unit rates</b><p>GeoJSON, DXF, planning PDFs and rate CSVs are processed by the scientific service.</p>
          <a className="wf-button" href={projectHref(project.id,'inputs')}>Continue to Inputs →</a></div>
        <p className="wf-muted">You can analyse the existing site without uploading a design.</p>
      </section>
    </div>
    {remote?.missing_information?.length > 0 && <section className="wf-panel"><h2>Missing information</h2>{remote.missing_information.map((m,i) => <p key={i}>{m.label || m.field || m.name}{m.reason ? ` · ${m.reason}` : ''}</p>)}</section>}
    <div className="wf-actions wf-sticky-actions"><button disabled={busy} onClick={() => act(() => save(), 'Draft saved in the project database.')}>Save draft</button>
      <button disabled={busy} onClick={() => act(() => save(true), 'Site saved and connected to the analysis service.')}>Save & connect site</button>
      <button className="wf-primary" disabled={busy} onClick={() => act(() => save(true,true), 'Site location confirmed.')}>Save & confirm location</button>
      {!setup && <a className="wf-button" href={projectHref(project.id,'inputs')}>2 · Inputs →</a>}
    </div>
    <section className="wf-run-banner"><div><h2>Ready to run a site analysis?</h2><p>Climate, satellite observations, vegetation and heat exposure are fetched for your saved location.</p></div>
      <button disabled={!remote?.project?.location_confirmed || busy} onClick={() => navigate(projectHref(project.id,'analysis'))}>Choose analyses →</button></section>
  </>;
}
