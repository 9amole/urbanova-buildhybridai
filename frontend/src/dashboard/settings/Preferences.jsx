import { useState } from 'react';
import { notify } from '../../auth/store';
import { fmtDateLong, saveSection, useSettings } from '../store';
import { ApplyBar, Card, CardHead, Field, Segmented, Select, UpdatedAt } from '../ui';

const ZONES = ['Africa/Cairo', 'Asia/Riyadh', 'Asia/Dubai', 'Europe/London', 'Europe/Berlin', 'America/New_York', 'America/Los_Angeles', 'Asia/Kolkata', 'UTC'];
export const cityOf = (zone) => (zone === 'UTC' ? 'UTC' : (zone.split('/').pop() || zone).replace(/_/g, ' '));
function tzLabel(zone) {
  let off = 'GMT';
  try { off = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'longOffset' }).formatToParts(new Date()).find((x) => x.type === 'timeZoneName')?.value || 'GMT'; } catch { /* unsupported zone */ }
  return `(${off === 'GMT' ? 'GMT+00:00' : off}) ${cityOf(zone)}`;
}
const pad = (n) => String(n).padStart(2, '0');
const sample = (fmt) => { const d = new Date(); const [D, M, Y] = [pad(d.getDate()), pad(d.getMonth() + 1), d.getFullYear()]; return fmt === 'DD/MM/YYYY' ? `${D}/${M}/${Y}` : fmt === 'MM/DD/YYYY' ? `${M}/${D}/${Y}` : `${Y}-${M}-${D}`; };

export default function Preferences() {
  const S = useSettings(); const saved = S.preferences;
  const [d, setD] = useState(saved); const [busy, setBusy] = useState(false);
  const dirty = ['language', 'units', 'theme', 'timezone', 'dateFormat'].some((k) => d[k] !== saved[k]);
  const zones = ZONES.includes(d.timezone) ? ZONES : [d.timezone, ...ZONES];
  const save = async () => {
    setBusy(true);
    try { await saveSection('preferences', { ...d, updatedAt: new Date().toISOString() }); notify('Preferences saved'); } catch (x) { notify(x.message || 'Could not save preferences.'); } finally { setBusy(false); }
  };
  const set = (k) => (val) => setD((x) => ({ ...x, [k]: val }));
  return (
    <div>
      <div className="d-grid2 d-cards">
        <Card>
          <CardHead icon="translate" title="Regional preferences" sub="Choose how language, time, and dates appear across Urbanova." />
          <Field label="Language" hint="Switching to Arabic will reload the interface in RTL (Right to Left) mode.">
            <Segmented label="Language" value={d.language} onChange={set('language')} options={[['en', 'English'], ['ar', 'العربية', { lang: 'ar' }]]} />
          </Field>
          <Field label="Timezone" hint="All timestamps for reports and logs will follow this timezone."><Select label="Timezone" value={d.timezone} onChange={set('timezone')} options={zones.map((z) => [z, tzLabel(z)])} /></Field>
          <Field label="Date Format" hint="How dates are displayed across your projects and reports"><Select label="Date format" value={d.dateFormat} onChange={set('dateFormat')} options={['DD/MM/YYYY', 'MM/DD/YYYY', 'YYYY-MM-DD'].map((f) => [f, `${f} — ${sample(f)}`])} /></Field>
        </Card>
        <Card>
          <CardHead icon="sliders" title="Workspace display" sub="Tailor measurements and appearance to your workflow." />
          <Field label="Units" hint="Measurement units for all site dimensions, areas, and distances"><Segmented label="Units" value={d.units} onChange={set('units')} options={[['metric', 'Metric'], ['imperial', 'Imperial']]} /></Field>
          <Field label="Theme"><Segmented label="Theme" value={d.theme} onChange={set('theme')} options={[['dark', 'Dark'], ['light', 'Light']]} /></Field>
          <div className="d-note"><span className="d-ico d-ico--w"><svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{d.theme === 'dark' ? <><path d="M20.5 13.2A8.5 8.5 0 1 1 10.8 3.5a6.8 6.8 0 0 0 9.7 9.7z" /><path d="M17 2.5v3.5M15.2 4.2h3.6" /></> : <><circle cx="12" cy="12" r="4" /><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4" /></>}</svg></span>
            <div><h3>{d.theme === 'dark' ? 'Dark theme' : 'Light theme'}</h3><p>{d.theme === 'dark' ? 'Dark mode is optimized for reduced eye strain during long engineering sessions' : 'Light mode keeps drawings and reports easy to read in bright offices and daylight'}</p></div>
          </div>
        </Card>
      </div>
      <UpdatedAt text={fmtDateLong(saved.updatedAt, saved.timezone)} />
      <ApplyBar title="Apply preference changes" sub="Settings sync across every device where you use Urbanova." dirty={dirty} busy={busy} onDiscard={() => setD(saved)} onSave={save} saveLabel="Save Preferences" />
    </div>
  );
}
