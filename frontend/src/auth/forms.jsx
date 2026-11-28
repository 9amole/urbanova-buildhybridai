import { useId, useState } from 'react';
import { COUNTRIES } from './options';

export const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
export const isUrl = (v) => { try { const u = new URL(v); return /^https?:$/.test(u.protocol); } catch { return false; } };

export function Field({ label, optional, error, full, htmlFor, children }) {
  return (
    <div className={'fld' + (full ? ' full' : '') + (error ? ' has-err' : '')}>
      <label htmlFor={htmlFor}>{label}{optional && <span> (optional)</span>}</label>
      {children}
      {error && <p className="fld__err" role="alert">{error}</p>}
    </div>
  );
}

export function TextField({ label, optional, error, full, ...input }) {
  const id = useId();
  return <Field label={label} optional={optional} error={error} full={full} htmlFor={id}><input id={id} className="inp" aria-invalid={!!error} {...input} /></Field>;
}

const Eye = ({ off }) => (
  <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12Z" /><circle cx="12" cy="12" r="3" />{off && <path d="M4 20 20 4" />}
  </svg>
);

export function PasswordField({ label, error, full, eye = true, ...input }) {
  const id = useId(); const [show, setShow] = useState(false);
  return (
    <Field label={label} error={error} full={full} htmlFor={id}>
      <div className="pw">
        <input id={id} className="inp" type={show ? 'text' : 'password'} aria-invalid={!!error} {...input} />
        {eye && <button type="button" className="pw__eye" aria-label={show ? 'Hide password' : 'Show password'} aria-pressed={show} onClick={() => setShow(!show)}><Eye off={!show} /></button>}
      </div>
    </Field>
  );
}

export function SelectField({ label, error, full, placeholder, options, value, ...rest }) {
  const id = useId();
  return (
    <Field label={label} error={error} full={full} htmlFor={id}>
      <div className="selwrap">
        <select id={id} className={'inp' + (value ? '' : ' is-empty')} value={value} aria-invalid={!!error} {...rest}>
          <option value="" disabled hidden>{placeholder}</option>
          {options.map((o) => <option key={o} value={o}>{o}</option>)}
        </select>
      </div>
    </Field>
  );
}

export function Flag({ iso }) {
  return <span className={'flag' + (iso === 'EG' ? ' flag--eg' : '')} aria-hidden="true">{iso === 'EG' ? '' : iso}</span>;
}

export function PhoneField({ label, error, dial, onDial, ...input }) {
  const id = useId(); const c = COUNTRIES.find((x) => x.dial === dial) || COUNTRIES[0];
  return (
    <Field label={label} error={error} htmlFor={id}>
      <div className={'inp phone' + (error ? ' bad' : '')}>
        <span className="phone__pick">
          <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.4" aria-hidden="true"><path d="m6 9 6 6 6-6" /></svg>
          <Flag iso={c.iso} />
          <select aria-label="Country code" value={dial} onChange={(e) => onDial(e.target.value)}>
            {COUNTRIES.map((x) => <option key={x.iso} value={x.dial}>{x.name} ({x.dial})</option>)}
          </select>
        </span>
        <span className="phone__dial">{dial}</span>
        <input id={id} type="tel" inputMode="tel" autoComplete="tel-national" aria-invalid={!!error} {...input} />
      </div>
    </Field>
  );
}

export function Check({ children, ...input }) {
  return <label className="chk"><input type="checkbox" {...input} /><span className="chk__box" aria-hidden="true" /><span>{children}</span></label>;
}

export const Back = () => <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="m15 5-7 7 7 7" /></svg>;
export const Close = () => <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" aria-hidden="true"><circle cx="12" cy="12" r="9.5" /><path d="m9 9 6 6M15 9l-6 6" /></svg>;
