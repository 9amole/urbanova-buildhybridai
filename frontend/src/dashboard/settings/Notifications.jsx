import { useState } from 'react';
import { notify } from '../../auth/store';
import { fmtDateLong, saveSection, useSettings } from '../store';
import { ApplyBar, Card, CardHead, UpdatedAt, Toggle } from '../ui';
import { Icon } from '../icons';
import { cityOf } from './Preferences';

const ROWS = [
  ['email', 'Email Notifications', 'Master control for receiving Urbanova notifications by email.'],
  ['analysisComplete', 'Analysis Complete', 'Get notified when a simulation or environmental analysis has finished processing.'],
  ['reportReady', 'Report Ready', 'Receive an email when a requested PDF or data export is ready to download.'],
  ['weekly', 'Weekly Summary', 'A Monday digest of project activity, usage, and outstanding team actions.'],
  ['product', 'Product Updates', 'Occasional release notes, new capabilities, and Urbanova platform news.'],
];

export default function Notifications() {
  const S = useSettings(); const saved = S.notifications; const tz = S.preferences.timezone;
  const [d, setD] = useState(saved); const [busy, setBusy] = useState(false);
  const dirty = ROWS.some(([k]) => d[k] !== saved[k]);
  const save = async () => {
    setBusy(true);
    try { await saveSection('notifications', { ...d, updatedAt: new Date().toISOString() }); notify('Notification settings saved'); } catch (x) { notify(x.message || 'Could not save notification settings.'); } finally { setBusy(false); }
  };
  return (
    <div>
      <div className="d-notif">
        <Card>
          <CardHead icon="bell" big title="Email notifications" sub="Control which workspace events are delivered to your inbox." />
          <ul className="d-rows">
            {ROWS.map(([k, t, s], i) => (
              <li key={k}><div><h3>{t}</h3><p>{s}</p></div><Toggle label={t} checked={!!d[k]} disabled={i > 0 && !d.email} onChange={(val) => setD({ ...d, [k]: val })} /></li>
            ))}
          </ul>
        </Card>
        <Card className="d-deliv">
          <div className="d-deliv__r"><span className="d-ico"><Icon n="send" size={20} /></span><div><h3>Delivery</h3><p>Current notification destination.</p></div></div>
          <div className="d-deliv__r d-deliv__r--l"><span className="d-ico d-ico--w"><Icon n="mailcheck" size={20} /></span><div><b>{S.profile.email || '—'}</b><p>Verified email</p></div></div>
          <div className="d-quiet"><h3>Quiet hours</h3><b>22:00–07:00 · {cityOf(tz)} time</b><p>Non-urgent notifications wait until quiet hours end.</p></div>
        </Card>
      </div>
      <UpdatedAt text={fmtDateLong(saved.updatedAt, tz)} />
      <ApplyBar title="Apply Notifications changes" sub="Settings sync across every device where you use Urbanova." dirty={dirty} busy={busy} onDiscard={() => setD(saved)} onSave={save} saveLabel="Save Notifications" />
    </div>
  );
}
