import { useEffect, useRef, useState } from 'react';
import { COMPANY_SIZES, COMPANY_TYPES, INDUSTRIES, LOCATIONS, ROLES } from './options';
import { Check, EMAIL, PasswordField, PhoneField, SelectField, TextField, isUrl } from './forms';
import GoogleSignInButton from './GoogleSignInButton';
import { createGoogleCredentialHandler } from './googleCredentialHandler';

const LinkBtn = ({ children, onClick, className = 'alink' }) => <button type="button" className={className} onClick={onClick}>{children}</button>;
const FormError = ({ msg }) => (msg ? <p className="form-err" role="alert">{msg}</p> : null);

/** Shared busy + error handling: `fn` may throw an Error whose message is shown in the form. */
function useSubmit(fn) {
  const [busy, setBusy] = useState(false); const [formErr, setFormErr] = useState('');
  const busyRef = useRef(false);
  const run = async (e) => {
    e?.preventDefault();
    if (busyRef.current) return;
    busyRef.current = true;
    setFormErr('');
    setBusy(true);
    try {
      await fn();
    } catch (x) {
      setFormErr(x.message || 'Something went wrong. Please try again.');
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  };
  return { busy, formErr, run, clearErr: () => setFormErr('') };
}

export function LoginView({ data, set, go, onLogin, onGoogleLogin, onForgot }) {
  const [err, setErr] = useState({}); const [fErr, setFErr] = useState(''); const [gBusy, setGBusy] = useState(false);
  const gBusyRef = useRef(false);
  // F-13: mounted/cancelled guard covers setGBusy AND error setters; no stale credential after unmount.
  const mountedRef = useRef(true);
  useEffect(() => { mountedRef.current = true; return () => { mountedRef.current = false; }; }, []);
  const clear = (k) => setErr((e) => ({ ...e, [k]: undefined }));
  const { busy, formErr, run, clearErr } = useSubmit(() => onLogin({ email: data.email.trim(), password: data.password, remember: data.keep }));
  const submit = (e) => {
    e.preventDefault(); setFErr(''); clearErr();
    const er = {}; if (!EMAIL.test(data.email.trim())) er.email = 'Enter a valid work email'; if (!data.password) er.password = 'Enter your password';
    setErr(er); if (!Object.keys(er).length) run();
  };
  const forgot = async () => {
    setFErr(''); clearErr();
    if (!EMAIL.test(data.email.trim())) return setErr({ email: 'Enter your work email first, then choose "Forgot password?"' });
    try { await onForgot(data.email.trim()); } catch (x) { setFErr(x.message); }
  };
  const handleGoogleCredential = createGoogleCredentialHandler({
    onGoogleLogin,
    setGBusy,
    setError: setFErr,
    clearError: () => { setFErr(''); clearErr(); },
    isMounted: () => mountedRef.current,
    getRemember: () => data.keep,
    busyRef: gBusyRef,
    errorMessage: 'Google sign-in failed.',
  });
  return (
    <form onSubmit={submit} noValidate>
      <div className="auth__sec"><p>Let's set up your profile so we can personalize your experience</p></div>
      <GoogleSignInButton mode="signin" disabled={busy || gBusy} onCredential={handleGoogleCredential} onError={(msg) => { clearErr(); setFErr(msg); }} />
      <div className="auth__grid">
        <TextField label="Work Email" type="email" autoComplete="email" placeholder="ahmed.nabil@urbanova.io" value={data.email} error={err.email} onChange={(e) => { set({ email: e.target.value }); clear('email'); }} />
        <PasswordField label="Password" autoComplete="current-password" placeholder="••••••••••••" value={data.password} error={err.password} onChange={(e) => { set({ password: e.target.value }); clear('password'); }} />
        <div className="full row-between">
          <Check checked={data.keep} onChange={(e) => set({ keep: e.target.checked })}>Keep me logged in</Check>
          <LinkBtn className="alink alink--thin" onClick={forgot}>Forgot password?</LinkBtn>
        </div>
      </div>
      <FormError msg={formErr || fErr} />
      <button className="btn btn--navy auth__btn" disabled={busy || gBusy}>{busy || gBusy ? 'Logging in…' : 'Log in'}</button>
      <p className="auth__alt">Don’t have an account ? <LinkBtn className="alink alink--thin" onClick={() => go('register')}>Sign up</LinkBtn></p>
    </form>
  );
}

export function PersonalView({ data, set, go, next, onGoogleLogin }) {
  const [err, setErr] = useState({}); const [gErr, setGErr] = useState(''); const [gBusy, setGBusy] = useState(false);
  const gBusyRef = useRef(false);
  // F-13: mounted/cancelled guard covers setGBusy AND error setters; no stale credential after unmount.
  const mountedRef = useRef(true);
  useEffect(() => { mountedRef.current = true; return () => { mountedRef.current = false; }; }, []);
  const clear = (k) => setErr((e) => ({ ...e, [k]: undefined }));
  const bind = (k) => ({ value: data[k], error: err[k], onChange: (e) => { set({ [k]: e.target.value }); clear(k); } });
  const submit = (e) => {
    e.preventDefault(); setGErr(''); const er = {};
    if (data.fullName.trim().length < 2) er.fullName = 'Enter your full name';
    if (!EMAIL.test(data.email.trim())) er.email = 'Enter a valid work email';
    if (!data.role) er.role = 'Select your role';
    if (!/^\d{6,14}$/.test(data.phone.replace(/[\s-]/g, ''))) er.phone = 'Enter a valid phone number';
    if (data.password.length < 8) er.password = 'Use at least 8 characters';
    if (data.confirm !== data.password) er.confirm = 'Passwords do not match';
    if (data.linkedin && !isUrl(data.linkedin)) er.linkedin = 'Enter a valid link starting with https://';
    setErr(er); if (!Object.keys(er).length) next();
  };
  const handleGoogleCredential = createGoogleCredentialHandler({
    onGoogleLogin,
    setGBusy,
    setError: setGErr,
    clearError: () => setGErr(''),
    isMounted: () => mountedRef.current,
    getRemember: () => data.keep,
    busyRef: gBusyRef,
    errorMessage: 'Google sign-up failed.',
  });
  return (
    <form onSubmit={submit} noValidate>
      <div className="auth__sec"><h3>Personal Info</h3><p>Let's set up your profile so we can personalize your experience</p></div>
      <GoogleSignInButton mode="signup" disabled={gBusy} onCredential={handleGoogleCredential} onError={setGErr} />
      <FormError msg={gErr} />
      {import.meta.env.VITE_HOSTED === 'true' && <p className="auth__note" role="note">On this hosted demo, please continue with Google: the server does not send email codes, so email sign-up cannot be verified.</p>}
      <div className="auth__grid">
        <TextField label="Full Name" autoComplete="name" placeholder="Ahmed Nabil" {...bind('fullName')} />
        <TextField label="Work Email" type="email" autoComplete="email" placeholder="ahmed.nabil@urbanova.io" {...bind('email')} />
        <SelectField label="Role" placeholder="e.g., Senior Urban Planner" options={ROLES} {...bind('role')} />
        <PhoneField label="Phone" dial={data.dial} onDial={(d) => set({ dial: d })} placeholder="50 284 9160" value={data.phone} error={err.phone} onChange={(e) => { set({ phone: e.target.value }); clear('phone'); }} />
        <PasswordField label="Password" autoComplete="new-password" placeholder="At least 8 characters" {...bind('password')} />
        <PasswordField label="Confirm Password" autoComplete="new-password" placeholder="Repeat your password" {...bind('confirm')} />
        <TextField full optional label="LinkedIn" placeholder="https://www.linkedin.com/in/mariam-salem-uix/" {...bind('linkedin')} />
      </div>
      <button className="btn btn--navy auth__btn" disabled={gBusy}>{gBusy ? 'Signing up…' : 'Continue'}</button>
      <p className="auth__alt">Already have an account? <LinkBtn onClick={() => go('login')}>Log in</LinkBtn></p>
    </form>
  );
}

export function CompanyView({ data, set, go, onRegister }) {
  const [err, setErr] = useState({});
  const clear = (k) => setErr((e) => ({ ...e, [k]: undefined }));
  const bind = (k) => ({ value: data[k], error: err[k], onChange: (e) => { set({ [k]: e.target.value }); clear(k); } });
  const { busy, formErr, run } = useSubmit(onRegister);
  const submit = (e) => {
    e?.preventDefault();
    if (busy) return;
    const er = {};
    if (!data.companyName.trim()) er.companyName = 'Enter your company name';
    if (!data.companyType) er.companyType = 'Select a company type';
    if (!data.companySize) er.companySize = 'Select a company size';
    if (!data.industry) er.industry = 'Select an industry';
    if (!data.location) er.location = 'Select a location';
    if (data.website && !isUrl(data.website)) er.website = 'Enter a valid link starting with https://';
    if (!data.terms) er.terms = 'Please accept the Terms of Use and Privacy Policy';
    setErr(er);
    if (!Object.keys(er).length) run();
  };
  const onKeyDown = (e) => {
    if (e.key === 'Enter') {
      submit(e);
    }
  };
  return (
    <form onSubmit={submit} onKeyDown={onKeyDown} noValidate>
      <div className="auth__sec"><h3>Company Info</h3><p>This helps us tailor the platform to your team's workflow</p></div>
      <div className="auth__grid">
        <TextField label="Company Name" autoComplete="organization" placeholder="Urbanova" {...bind('companyName')} />
        <SelectField label="Company Type" placeholder="e.g., Consulting Office" options={COMPANY_TYPES} {...bind('companyType')} />
        <SelectField label="Company Size" placeholder="e.g., 51-200" options={COMPANY_SIZES} {...bind('companySize')} />
        <SelectField label="Industry" placeholder="e.g., Urban Planning" options={INDUSTRIES} {...bind('industry')} />
        <SelectField label="Location" placeholder="Select a country" options={LOCATIONS} {...bind('location')} />
        <TextField optional label="Website" type="url" placeholder="https://www.example.com" {...bind('website')} />
      </div>
      <div className="terms">
        <Check checked={data.terms} onChange={(e) => { set({ terms: e.target.checked }); clear('terms'); }}>By clicking on Register a new user, you agree to the Terms of Use and Privacy Policy!</Check>
        {err.terms && <p className="fld__err" role="alert">{err.terms}</p>}
      </div>
      <FormError msg={formErr} />
      <button className="btn btn--navy auth__btn" disabled={busy}>{busy ? 'Creating…' : 'Continue'}</button>
      <p className="auth__alt">Already have an account? <LinkBtn onClick={() => go('login')}>Log in</LinkBtn></p>
    </form>
  );
}

const mmss = (s) => `00:${String(s).padStart(2, '0')}`;

/** 6-digit code screen. `onSubmitCode(code)` / `onResend()` may throw an Error to show a message. */
export function VerifyView({ email, onSubmitCode, onResend }) {
  const [digits, setDigits] = useState(Array(6).fill(''));
  const [left, setLeft] = useState(59); const [err, setErr] = useState(''); const [busy, setBusy] = useState(false);
  const refs = useRef([]);
  useEffect(() => { if (left <= 0) return; const t = setTimeout(() => setLeft((l) => l - 1), 1000); return () => clearTimeout(t); }, [left]);
  const reset = () => { setDigits(Array(6).fill('')); refs.current[0]?.focus(); };
  const submit = async (code) => {
    setBusy(true); setErr('');
    try { await onSubmitCode(code); } catch (x) { setErr(x.message || 'Invalid code. Please try again.'); reset(); } finally { setBusy(false); }
  };
  const change = (i, v) => {
    const c = v.replace(/\D/g, '').slice(-1); const n = [...digits]; n[i] = c; setDigits(n); setErr('');
    if (c && i < 5) refs.current[i + 1].focus();
    if (n.every(Boolean)) submit(n.join(''));
  };
  const key = (i, e) => {
    if (e.key === 'Backspace' && !digits[i] && i > 0) refs.current[i - 1].focus();
    if (e.key === 'ArrowLeft' && i > 0) refs.current[i - 1].focus();
    if (e.key === 'ArrowRight' && i < 5) refs.current[i + 1].focus();
  };
  const paste = (e) => {
    const t = e.clipboardData.getData('text').replace(/\D/g, '').slice(0, 6); if (!t) return; e.preventDefault();
    setDigits(Array.from({ length: 6 }, (_, i) => t[i] || '')); refs.current[Math.min(t.length, 5)].focus(); if (t.length === 6) submit(t);
  };
  const resend = async () => {
    setErr('');
    try { await onResend(); setLeft(59); reset(); } catch (x) { setErr(x.message); }
  };
  return (
    <div>
      <div className="auth__sec auth__sec--tight"><p>We have sent a secure confirmation code to your registered email: {email || 'me@email.com'}</p></div>
      <div className={'otp' + (err ? ' err' : '')} role="group" aria-label="Verification code" onPaste={paste}>
        {digits.map((d, i) => (
          <input key={i} ref={(el) => (refs.current[i] = el)} className={d ? 'filled' : undefined} value={d} inputMode="numeric" autoComplete={i === 0 ? 'one-time-code' : 'off'} maxLength={1}
            aria-label={`Digit ${i + 1} of 6`} readOnly={busy} onChange={(e) => change(i, e.target.value)} onKeyDown={(e) => key(i, e)} onFocus={(e) => e.target.select()} />
        ))}
      </div>
      <FormError msg={err} />
      <p className="resend" aria-live="polite">Resend code in <b>{mmss(left)}</b></p>
      <button type="button" className="btn btn--navy auth__btn auth__btn--c" disabled={left > 0 || busy} onClick={resend}>Resend</button>
    </div>
  );
}

export function ResetView({ onReset }) {
  const [v, setV] = useState({ pw: '', confirm: '' }); const [err, setErr] = useState({});
  const { busy, formErr, run } = useSubmit(() => onReset(v.pw, v.confirm));
  const submit = (e) => {
    e.preventDefault(); const er = {};
    if (v.pw.length < 8) er.pw = 'Use at least 8 characters'; if (v.confirm !== v.pw) er.confirm = 'Passwords do not match';
    setErr(er); if (!Object.keys(er).length) run();
  };
  return (
    <form onSubmit={submit} noValidate>
      <div className="auth__sec"><p>Your new password must be different from previously used passwords</p></div>
      <div className="auth__grid auth__grid--1">
        <PasswordField label="New Password" autoComplete="new-password" placeholder="At least 8 characters" value={v.pw} error={err.pw} onChange={(e) => { setV({ ...v, pw: e.target.value }); setErr({ ...err, pw: undefined }); }} />
        <PasswordField label="Confirm New Password" autoComplete="new-password" placeholder="Repeat your new password" value={v.confirm} error={err.confirm} onChange={(e) => { setV({ ...v, confirm: e.target.value }); setErr({ ...err, confirm: undefined }); }} />
      </div>
      <FormError msg={formErr} />
      <button className="btn btn--navy auth__btn" disabled={busy}>{busy ? 'Saving…' : 'Reset Password'}</button>
    </form>
  );
}
