import { useState } from 'react';
import { api } from '../../api';
import { notify } from '../../auth/store';
import { Icon } from '../icons';
import { SETTINGS, saveSection, useSettings } from '../store';
import { Card, Confirm, Field, Modal } from '../ui';

const CATALOG = [
  { id: 'autodesk', name: 'Autodesk', cat: 'CAD & BIM', icon: 'autodesk', desc: 'Import DWG, DXF, and Revit project data directly into your Urbanova workspace.', idle: 'No workspace connected' },
  { id: 'arcgis', name: 'ArcGIS', cat: 'GEOSPATIAL', icon: 'arcgis', desc: 'Sync maps, feature layers, and spatial datasets from your ArcGIS organization.', idle: 'No workspace connected' },
  { id: 'slack', name: 'Slack', cat: 'COLLABORATION', icon: 'slack', desc: 'Send analysis, report, and project activity notifications to team channels.', idle: 'No workspace connected' },
  { id: 'drive', name: 'Google Drive', cat: 'FILE STORAGE', icon: 'drive', desc: 'Access design packages and save generated reports in shared Drive folders.', idle: 'No workspace connected' },
  { id: 'dropbox', name: 'Dropbox', cat: 'FILE STORAGE', icon: 'dropbox', desc: 'Import project files and keep Urbanova exports synchronized with Dropbox.', idle: 'No account connected' },
];

export default function Integrations() {
  const S = useSettings(); const conn = S.integrations || {};
  const [q, setQ] = useState(''); const [target, setTarget] = useState(null); const [off, setOff] = useState(null); const [name, setName] = useState(''); const [err, setErr] = useState('');
  const count = CATALOG.filter((c) => conn[c.id]).length;
  const list = CATALOG.filter((c) => `${c.name} ${c.cat}`.toLowerCase().includes(q.trim().toLowerCase()));
  const write = (next) => saveSection('integrations', next).catch((x) => notify(x.message || 'Could not update the integration.'));
  const connect = async (e) => {
    e.preventDefault(); if (name.trim().length < 2) return setErr('Enter the account or workspace name');
    await write({ ...conn, [target.id]: { detail: `Connected as ${name.trim()}` } }); notify(`${target.name} connected`); setTarget(null);
  };
  const disconnect = async () => { const { [off.id]: _, ...rest } = conn; await write(rest); notify(`${off.name} disconnected`); setOff(null); };
  const docs = `${api.baseUrl || location.origin}/swagger`;

  return (
    <div className="d-stack">
      <div className="d-intro"><span className="d-ico"><Icon n="link" size={20} /></span><div><h2>Integration Catalog</h2><p>Connect the tools your planning and engineering teams use every day.</p></div></div>
      <Card className="d-conn">
        <div><h2>Connected tools</h2><p>{count} of {CATALOG.length} available integrations are connected to this workspace.</p></div>
        <label className="d-search"><Icon n="search" size={18} /><input value={q} onChange={(e) => setQ(e.target.value)} placeholder="Search integrations…" aria-label="Search integrations" /></label>
      </Card>
      <div className="d-integ">
        {list.map((c) => { const on = conn[c.id]; return (
          <Card key={c.id} className="d-ic">
            <div className="d-ic__h"><span className="d-ic__i"><Icon n={c.icon} size={26} /></span><div><h3>{c.name}</h3><small>{c.cat}</small></div><span className={'d-s2' + (on ? ' on' : '')}>{on ? 'Connected' : 'Not connected'}</span></div>
            <p className="d-ic__d">{c.desc}</p>
            <div className="d-ic__f"><div><small>{on ? 'Connection' : 'Status'}</small><b title={on ? on.detail : c.idle}>{on ? on.detail : c.idle}</b></div>
              {on ? <button type="button" className="btn d-btn d-btn--danger" onClick={() => setOff(c)}>Disconnect</button> : <button type="button" className="btn btn--navy d-btn" onClick={() => { setName(''); setErr(''); setTarget(c); }}>Connect</button>}</div>
          </Card>); })}
        {!q && <div className="d-ic d-ic--more"><span className="d-ic__i d-ic__i--r"><Icon n="webhook" size={26} /></span><h3>Need another integration?</h3><p>Use the Urbanova API or request a native connector for your workflow.</p><a className="btn btn--navy d-btn" href={docs} target="_blank" rel="noreferrer">View API Docs</a></div>}
        {q && !list.length && <p className="d-empty d-empty--l">No integrations match “{q}”.</p>}
      </div>
      <Modal open={!!target} onClose={() => setTarget(null)} title={`Connect ${target?.name || ''}`}>
        <form onSubmit={connect} noValidate className="d-modal__form">
          <Field label="Account or workspace" error={err} id="integ-name"><input id="integ-name" className="d-inp" autoFocus value={name} onChange={(e) => { setName(e.target.value); setErr(''); }} placeholder="e.g. Nabil Urban Systems" /></Field>
          {!SETTINGS.remote && <p className="d-hint">The sign-in with {target?.name} is not wired yet. This records the connection for this workspace only.</p>}
          <div className="d-modal__f"><button type="button" className="btn d-btn d-btn--ghost" onClick={() => setTarget(null)}>Cancel</button><button className="btn btn--navy d-btn">Connect</button></div>
        </form>
      </Modal>
      <Confirm open={!!off} danger title={`Disconnect ${off?.name || ''}?`} confirmLabel="Disconnect" text="Urbanova will stop syncing data with this tool." onClose={() => setOff(null)} onConfirm={disconnect} />
    </div>
  );
}
