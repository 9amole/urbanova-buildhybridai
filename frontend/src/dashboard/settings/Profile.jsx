import { useRef, useState } from 'react';
import { asset } from '../../assets';
import { notify } from '../../auth/store';
import { EMAIL } from '../../auth/forms';
import { Icon } from '../icons';
import { fmtDateLong, saveSection, useSettings } from '../store';
import { Avatar, Field, UpdatedAt } from '../ui';

const FIELDS = ['fullName', 'email', 'role', 'company', 'phone', 'workspace', 'gender', 'recoveryEmail'];
export const photoSrc = (photo) => (photo === 'demo' ? asset('demo-avatar.jpg') : photo);

export default function Profile() {
  const S = useSettings(); const p = S.profile;
  const [editing, setEditing] = useState(false); const [draft, setDraft] = useState(p); const [err, setErr] = useState({}); const [busy, setBusy] = useState(false);
  const file = useRef(null);
  const v = editing ? draft : p;
  const pct = Math.round((FIELDS.filter((k) => String(p[k] || '').trim()).length / FIELDS.length) * 100);
  const set = (k, val) => { setDraft((d) => ({ ...d, [k]: val })); setErr((e) => ({ ...e, [k]: undefined })); };

  const pick = (e) => {
    const f = e.target.files?.[0]; e.target.value = ''; if (!f) return;
    if (!/^image\/(png|jpeg)$/.test(f.type)) return setErr({ photo: 'Use a JPG or PNG image.' });
    if (f.size > 5 * 1024 * 1024) return setErr({ photo: 'The image must be 5 MB or smaller.' });
    const img = new Image(), url = URL.createObjectURL(f);
    img.onload = () => { // square crop, 256px, so it stays small in storage
      const c = document.createElement('canvas'); c.width = c.height = 256; const m = Math.min(img.width, img.height);
      c.getContext('2d').drawImage(img, (img.width - m) / 2, (img.height - m) / 2, m, m, 0, 0, 256, 256);
      set('photo', c.toDataURL('image/jpeg', 0.85)); URL.revokeObjectURL(url);
    };
    img.onerror = () => setErr({ photo: 'That image could not be read.' }); img.src = url;
  };
  const start = () => { setDraft(p); setErr({}); setEditing(true); };
  const discard = () => { setEditing(false); setErr({}); };
  const save = async () => {
    const er = {};
    if (draft.fullName.trim().length < 2) er.fullName = 'Enter your full name';
    if (draft.phone && !/^\+?\d[\d\s-]{5,17}$/.test(draft.phone.trim())) er.phone = 'Enter a valid phone number';
    if (draft.recoveryEmail && !EMAIL.test(draft.recoveryEmail.trim())) er.recoveryEmail = 'Enter a valid email address';
    setErr(er); if (Object.keys(er).length) return;
    setBusy(true);
    try { await saveSection('profile', { ...draft, fullName: draft.fullName.trim(), role: draft.role.trim(), phone: draft.phone.trim(), recoveryEmail: draft.recoveryEmail.trim(), updatedAt: new Date().toISOString() }); setEditing(false); notify('Profile updated'); }
    catch (x) { setErr({ form: x.message || 'Could not save your profile.' }); } finally { setBusy(false); }
  };
  const inp = (k, extra = {}) => <input className="d-inp" value={v[k] || ''} readOnly={!editing || extra.readOnly} placeholder={extra.placeholder || '—'} aria-invalid={!!err[k]} onChange={(e) => set(k, e.target.value)} {...extra} />;

  return (
    <div className="d-profile">
      <div className="d-photo">
        <Avatar name={v.fullName} photo={photoSrc(v.photo)} size={88} />
        <div className="d-photo__t">
          <h2>Profile photo</h2><p>JPG or PNG up to 5 MB. A square image works best across the workspace.</p>
          {editing && (
            <div className="d-photo__b">
              <input ref={file} type="file" accept="image/png,image/jpeg" hidden onChange={pick} />
              <button type="button" className="btn d-btn d-btn--soft d-btn--sm" onClick={() => file.current.click()}><Icon n="fileup" size={16} />Upload new photo</button>
              <button type="button" className="btn btn--navy d-btn d-btn--sm" disabled={!v.photo} onClick={() => set('photo', null)}>Remove</button>
            </div>
          )}
          {err.photo && <p className="d-err" role="alert">{err.photo}</p>}
        </div>
        <div className="d-complete"><small>PROFILE COMPLETENESS</small><b>{pct}% complete</b><span>Visible to your workspace team.</span></div>
      </div>
      <h2 className="d-sec">Personal Info</h2>
      <div className="d-grid2 d-pgrid">
        <Field label="Full Name" error={err.fullName} className={editing ? 'is-edit' : ''}>{inp('fullName', { autoFocus: editing, placeholder: 'Your name' })}</Field>
        <Field label="Email" hint="Used for sign in and billing notices.">{inp('email', { readOnly: true })}</Field>
        <Field label="Role" className={editing ? 'is-edit' : ''}>{inp('role')}</Field>
        <Field label="Company">{inp('company', { readOnly: true })}</Field>
        <Field label="Phone" error={err.phone} className={editing ? 'is-edit' : ''}>{inp('phone', { type: 'tel' })}</Field>
        <Field label="Workspace" hint="Managed by your workspace administrator.">{inp('workspace', { readOnly: true })}</Field>
        <Field label="Gender" className={editing ? 'is-edit' : ''}>
          <div className="d-radios" role="radiogroup" aria-label="Gender">
            {[['male', 'Male'], ['female', 'Female']].map(([val, text]) => (
              <button key={val} type="button" role="radio" aria-checked={v.gender === val} disabled={!editing} className={v.gender === val ? 'on' : ''} onClick={() => set('gender', val)}><i />{text}</button>
            ))}
          </div>
        </Field>
        <Field label="Recovery Email" error={err.recoveryEmail} hint="Used to recover your account if you lose access to your work email" className={editing ? 'is-edit' : ''}>{inp('recoveryEmail', { type: 'email' })}</Field>
      </div>
      <UpdatedAt text={fmtDateLong(p.updatedAt, S.preferences.timezone)} />
      {err.form && <p className="d-err" role="alert">{err.form}</p>}
      <div className="d-foot">
        {editing ? (<><button type="button" className="btn d-btn d-btn--ghost" onClick={discard}>Discard</button><button type="button" className="btn btn--navy d-btn" disabled={busy} onClick={save}>{busy ? 'Saving…' : 'Save Changes'}</button></>)
          : <button type="button" className="btn btn--navy d-btn" onClick={start}>Edit Profile</button>}
      </div>
    </div>
  );
}
