import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../api';
import { Back, Close } from './forms';
import { rememberRegistration } from '../dashboard/store';
import { closeAuth, notify, setView, useAuthUI } from './store';
import { CompanyView, LoginView, PersonalView, ResetView, VerifyView } from './views';

// The Create Account design has no city field, but the API payload carries one.
const DEFAULT_CITY = 'Cairo';

const EMPTY = {
  fullName: '', email: '', role: '', dial: '+20', phone: '', password: '', confirm: '', linkedin: '',
  companyName: '', companyType: '', companySize: '', industry: '', location: 'Egypt', website: '', terms: false, keep: true,
};
const TITLES = { login: 'Log in', register: 'Create Account', company: 'Create Account', verify: 'Enter verification code', reset: 'Reset Password' };

/** Readable message from an ApiError: field errors first (RFC 7807 `errors`), then detail/title. */
export const errText = (err, fallback) => {
  if (!(err instanceof ApiError)) return fallback;
  const fields = Object.values(err.fieldErrors || {}).flat().filter(Boolean);
  return fields.length ? fields.slice(0, 3).join(' ') : err.detail || err.title || fallback;
};
/** Runs an API call and turns any failure into a plain Error the forms can display. */
const call = async (fn, fallback) => { try { return await fn(); } catch (e) { throw new Error(errText(e, fallback)); } };

const toE164 = (dial, raw) => { const d = raw.replace(/\D/g, '').replace(/^0+/, ''); return d ? `${dial}${d}` : null; };

export default function AuthLayer() {
  const { view, toast } = useAuthUI();
  const ref = useRef(null);
  const [data, setData] = useState(EMPTY);
  const [purpose, setPurpose] = useState('register'); // why the code screen is open: 'register' | 'reset'
  const [resetToken, setResetToken] = useState('');   // reset-password token: the emailed code, or ?token= from a link
  const [viaLink, setViaLink] = useState(false);      // Reset Password was opened from an emailed link (no code screen before it)
  const set = (patch) => setData((d) => ({ ...d, ...patch }));

  // Restore a stored session on load (validates it with GET /api/auth/me)
  useEffect(() => {
    let restoring = false;
    const restore = async () => {
      if (restoring || !api.session || api.session.displayName) return;
      restoring = true;
      try { await api.me(); } catch (err) { if (err instanceof ApiError && err.status === 401) api.signOut(); } finally { restoring = false; }
    };
    restore();
    return api.onSessionChange(restore);
  }, []);

  // A password-reset link (?token=… or #token=…) opens Reset Password directly.
  // Invitation links also carry ?token= in the hash; those belong to AcceptInvite.
  useEffect(() => {
    const handleToken = () => {
      const hashPart = location.hash.replace(/^#/, '');
      if (/^\/accept-invite(?:\?|$)/.test(hashPart)) return;
      const searchParams = new URLSearchParams(location.search);
      const hashParams = new URLSearchParams(hashPart.includes('?') ? hashPart.split('?')[1] : hashPart);
      const t = searchParams.get('token') || searchParams.get('resetToken') || hashParams.get('token') || hashParams.get('resetToken');
      if (!t) return;
      setResetToken(t); setViaLink(true); setPurpose('reset'); setView('reset');
      searchParams.delete('token'); searchParams.delete('resetToken');
      hashParams.delete('token'); hashParams.delete('resetToken');
      const restSearch = searchParams.toString();
      const restHash = hashParams.toString();
      history.replaceState(null, '', location.pathname + (restSearch ? `?${restSearch}` : '') + (restHash ? `#${restHash}` : ''));
    };
    handleToken();
    window.addEventListener('hashchange', handleToken);
    return () => window.removeEventListener('hashchange', handleToken);
  }, []);

  useEffect(() => {
    const d = ref.current;
    if (view && !d.open) d.showModal();
    if (!view && d.open) d.close();
  }, [view]);
  useEffect(() => { // focus the first field of every screen
    if (!view) return;
    const t = setTimeout(() => ref.current?.querySelector('input:not([type=checkbox]),select')?.focus(), 40);
    return () => clearTimeout(t);
  }, [view]);

  const close = () => ref.current.close();
  const back = { company: 'register', verify: purpose === 'register' ? 'company' : 'login', reset: viaLink ? undefined : 'verify' }[view];
  const startVerify = (p) => { setPurpose(p); setView('verify'); };

  // --- API-connected actions -------------------------------------------------
  const login = ({ email, password, remember }) => call(async () => { await api.login({ email, password, remember }); closeAuth(); }, 'Invalid email or password.');

  // Sign in with Google: send ONLY the Google ID token to .NET POST /api/auth/google; reuse existing Urbanova session handling.
  // The Google token is never stored or logged; never calls Python. Existing login/register/company flows are unaffected.
  const googleLogin = ({ idToken, remember = true }) => call(async () => {
    await api.googleLogin({ idToken, remember });
    notify('Signed in with Google.');
    setData(EMPTY);
    closeAuth();
  }, 'Google sign-in failed. Please try again.');

  const registeringRef = useRef(false);
  const register = () => {
    if (registeringRef.current) return Promise.resolve();
    registeringRef.current = true;
    return call(async () => {
      try {
        await api.registerWithCompany({
          fullName: data.fullName.trim(), email: data.email.trim(), password: data.password, confirmPassword: data.confirm,
          phoneNumber: toE164(data.dial, data.phone), role: data.role, linkedIn: data.linkedin.trim() || null,
          company: { name: data.companyName.trim(), companyType: data.companyType, companySize: data.companySize, industry: data.industry, country: data.location, city: DEFAULT_CITY, website: data.website.trim() || null },
        });
        rememberRegistration(data.email.trim(), { role: data.role, phone: toE164(data.dial, data.phone), company: data.companyName.trim(), workspace: `${data.companyName.trim()} / ${data.location}` });
        startVerify('register');
      } finally {
        registeringRef.current = false;
      }
    }, 'Registration failed. Please check your data.');
  };

  const verifyCode = (code) => call(async () => {
    if (purpose === 'reset') { setResetToken(code); setView('reset'); return; } // the code is checked when the new password is submitted
    await api.verifyEmailOtp({ email: data.email.trim(), code });
    try { await api.login({ email: data.email.trim(), password: data.password, remember: data.keep }); notify('Account created. Welcome to Urbanova!'); closeAuth(); setData(EMPTY); }
    catch { notify('Email verified. Please log in.'); setView('login'); }
  }, 'Invalid or expired verification code.');

  const resend = () => call(async () => {
    if (purpose === 'register') await api.resendVerification({ email: data.email.trim() }); else await api.forgotPassword({ email: data.email.trim() });
    notify('A new code was sent to your email');
  }, 'Failed to resend the code.');

  const forgot = (email) => call(async () => { await api.forgotPassword({ email }); setViaLink(false); startVerify('reset'); }, 'Could not start the password reset.');

  const reset = (pw, confirm) => call(async () => {
    await api.resetPassword({ token: resetToken, newPassword: pw, confirmPassword: confirm });
    notify('Password updated. You can log in now.'); setResetToken(''); setViaLink(false); set({ password: '' }); setView('login');
  }, 'Invalid or expired reset code.');

  return (
    <>
      <dialog ref={ref} className={'auth' + (view === 'verify' || view === 'reset' ? ' auth--sm' : '')} aria-labelledby="authTitle"
        onClose={() => setView(null)} onClick={(e) => { if (e.target === ref.current) close(); }}>
        {view && (
          <div className="auth__in">
            <div className="auth__head">
              {back ? <button className="auth__ico" aria-label="Back" onClick={() => setView(back)}><Back /></button> : <span />}
              <h2 id="authTitle">{TITLES[view]}</h2>
              <button className="auth__ico" aria-label="Close" onClick={close}><Close /></button>
            </div>
            {(view === 'register' || view === 'company') && (
              <div className="auth__steps" role="img" aria-label={`Step ${view === 'register' ? 1 : 2} of 2`}><i className="on" /><i className={view === 'company' ? 'on' : undefined} /></div>
            )}
            {view === 'login' && <LoginView data={data} set={set} go={setView} onLogin={login} onGoogleLogin={googleLogin} onForgot={forgot} />}
            {view === 'register' && <PersonalView data={data} set={set} go={setView} next={() => setView('company')} onGoogleLogin={googleLogin} />}
            {view === 'company' && <CompanyView data={data} set={set} go={setView} onRegister={register} />}
            {view === 'verify' && <VerifyView key={purpose} email={data.email.trim()} onSubmitCode={verifyCode} onResend={resend} />}
            {view === 'reset' && <ResetView onReset={reset} />}
          </div>
        )}
      </dialog>
      {toast && <div className="toast" role="status">{toast}</div>}
    </>
  );
}
