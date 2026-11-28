import { useEffect, useId, useRef, useState } from 'react';
import { Icon } from './icons';

export const Card = ({ className = '', children, ...p }) => <section className={'d-card ' + className} {...p}>{children}</section>;

export function CardHead({ icon, title, sub, right, big }) {
  return (
    <div className={'d-head' + (big ? ' d-head--big' : '')}>
      {icon && <span className="d-ico"><Icon n={icon} size={20} /></span>}
      <div className="d-head__t"><h2>{title}</h2>{sub && <p>{sub}</p>}</div>
      {right && <div className="d-head__r">{right}</div>}
    </div>
  );
}

export function Toggle({ checked, onChange, disabled, label }) {
  return (
    <span className="d-tgl">
      <b>{checked ? 'On' : 'Off'}</b>
      <button type="button" role="switch" aria-checked={checked} aria-label={label} disabled={disabled} className={'d-switch' + (checked ? ' on' : '')} onClick={() => onChange(!checked)}><i /></button>
    </span>
  );
}

export function Segmented({ value, onChange, options, label }) {
  return (
    <div className="d-seg" role="radiogroup" aria-label={label}>
      {options.map(([v, text, attrs]) => (
        <button key={v} type="button" role="radio" aria-checked={value === v} className={value === v ? 'on' : ''} onClick={() => onChange(v)} {...attrs}>{text}</button>
      ))}
    </div>
  );
}

export function Field({ label, hint, error, children, className = '', id }) {
  return <div className={'d-fld ' + className}><label htmlFor={id}>{label}</label>{children}{error ? <p className="d-err" role="alert">{error}</p> : hint && <p className="d-hint">{hint}</p>}</div>;
}
export function Select({ value, onChange, options, label, ...rest }) {
  const id = useId();
  return (
    <div className="d-sel">
      <select id={id} aria-label={label} value={value} onChange={(e) => onChange(e.target.value)} {...rest}>{options.map(([v, t]) => <option key={v} value={v}>{t}</option>)}</select>
      <Icon n="chevdown" size={18} />
    </div>
  );
}

export const Progress = ({ value, max, label }) => {
  const pct = !max || max === Infinity ? (value ? 8 : 0) : Math.min(100, (value / max) * 100);
  return <div className="d-prog" role="progressbar" aria-label={label} aria-valuenow={value} aria-valuemax={max === Infinity ? undefined : max}><i style={{ width: pct + '%' }} /></div>;
};
export const UsageRow = ({ label, value, max, text }) => (
  <div className="d-usage"><div><b>{label}</b><span>{text ?? `${value} / ${max === Infinity ? '∞' : max}`}</span></div><Progress value={value} max={max} label={label} /></div>
);
export const Badge = ({ tone = 'gray', children }) => <span className={'d-badge d-badge--' + tone}>{children}</span>;

/** Modal built on <dialog>: focus trap, Esc, backdrop click. */
export function Modal({ open, onClose, title, children, wide }) {
  const ref = useRef(null); const id = useId();
  useEffect(() => { const d = ref.current; if (open && !d.open) d.showModal(); if (!open && d.open) d.close(); }, [open]);
  return (
    <dialog ref={ref} className={'d-modal' + (wide ? ' d-modal--wide' : '')} aria-labelledby={id} onClose={onClose} onClick={(e) => { if (e.target === ref.current) ref.current.close(); }}>
      {open && <div className="d-modal__in"><div className="d-modal__h"><h3 id={id}>{title}</h3><button type="button" className="d-x" aria-label="Close" onClick={() => ref.current.close()}><Icon n="x" size={18} /></button></div>{children}</div>}
    </dialog>
  );
}
export function Confirm({ open, title, text, confirmLabel = 'Confirm', danger, onConfirm, onClose, busy }) {
  return (
    <Modal open={open} onClose={onClose} title={title}>
      <p className="d-modal__p">{text}</p>
      <div className="d-modal__f"><button type="button" className="btn d-btn d-btn--ghost" onClick={onClose}>Cancel</button><button type="button" className={'btn d-btn ' + (danger ? 'd-btn--danger' : 'btn--navy')} disabled={busy} onClick={onConfirm}>{busy ? 'Please wait…' : confirmLabel}</button></div>
    </Modal>
  );
}

/** Small popover anchored to its trigger; closes on outside click / Esc. */
export function Popover({ trigger, children, align = 'right', label }) {
  const [open, setOpen] = useState(false); const ref = useRef(null);
  useEffect(() => {
    if (!open) return;
    const off = (e) => { if (!ref.current?.contains(e.target)) setOpen(false); };
    const esc = (e) => { if (e.key === 'Escape') setOpen(false); };
    document.addEventListener('mousedown', off); document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('mousedown', off); document.removeEventListener('keydown', esc); };
  }, [open]);
  return (
    <div className="d-pop" ref={ref}>
      {trigger({ open, toggle: () => setOpen((o) => !o), 'aria-haspopup': 'menu', 'aria-expanded': open, 'aria-label': label })}
      {open && <div className={'d-pop__m d-pop__m--' + align} role="menu" onClick={() => setOpen(false)}>{children}</div>}
    </div>
  );
}

export function Avatar({ name, photo, size = 48 }) {
  const initials = (name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join('') || '?';
  return photo ? <img className="d-av" style={{ width: size, height: size }} src={photo} alt="" /> : <span className="d-av d-av--i" style={{ width: size, height: size, fontSize: size * 0.34 }} aria-hidden="true">{initials}</span>;
}

/** "Apply … changes" bar used by Preferences / Notifications. */
export function ApplyBar({ title, sub, dirty, busy, onDiscard, onSave, saveLabel }) {
  return (
    <div className="d-apply">
      <div><h3>{title}</h3><p>{sub}</p></div>
      <div className="d-apply__b"><button type="button" className="btn d-btn d-btn--ghost" disabled={!dirty || busy} onClick={onDiscard}>Discard</button><button type="button" className="btn btn--navy d-btn" disabled={!dirty || busy} onClick={onSave}>{busy ? 'Saving…' : saveLabel}</button></div>
    </div>
  );
}
export const UpdatedAt = ({ text }) => (text ? <p className="d-updated">Last updated {text}</p> : null);
