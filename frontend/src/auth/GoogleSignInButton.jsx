import { useEffect, useRef, useState } from 'react';
import { getGoogleClientId, initGoogleIdentity, loadGoogleIdentityScript } from './googleIdentity';

// Sign in with Google via Google Identity Services rendered button (NOT One Tap; no auto_select).
// Safe-disabled without VITE_GOOGLE_CLIENT_ID. Loading + failure states are accessible. Failed
// script load can retry. The Google ID token goes ONLY to the parent, which sends it to .NET
// POST /api/auth/google; it is never stored, logged or sent anywhere else (never Python).

function GoogleLogo() {
  return (
    <svg className="auth__google-ico" viewBox="0 0 24 24" aria-hidden="true">
      <path fill="#4285F4" d="M22.56 12.25c0-.78-.07-1.53-.2-2.25H12v4.26h5.92c-.26 1.37-1.04 2.53-2.21 3.31v2.77h3.57c2.08-1.92 3.28-4.74 3.28-8.09z" />
      <path fill="#34A853" d="M12 23c2.97 0 5.46-.98 7.28-2.66l-3.57-2.77c-.98.66-2.23 1.06-3.71 1.06-2.86 0-5.29-1.93-6.16-4.53H2.18v2.84C3.99 20.53 7.7 23 12 23z" />
      <path fill="#FBBC05" d="M5.84 14.09c-.22-.66-.35-1.36-.35-2.09s.13-1.43.35-2.09V7.07H2.18C1.43 8.55 1 10.22 1 12s.43 3.45 1.18 4.93l3.66-2.84z" />
      <path fill="#EA4335" d="M12 5.38c1.62 0 3.06.56 4.21 1.64l3.15-3.15C17.45 2.09 14.97 1 12 1 7.7 1 3.99 3.47 2.18 7.07l3.66 2.84c.87-2.6 3.3-4.53 6.16-4.53z" />
    </svg>
  );
}

export default function GoogleSignInButton({
  mode = 'signin',
  disabled = false,
  dividerPosition = 'bottom',
  onCredential,
  onError,
  clientId: clientIdProp,
}) {
  // optional explicit clientId for tests; production reads VITE_GOOGLE_CLIENT_ID
  const clientId = clientIdProp ?? getGoogleClientId();
  const wrapRef = useRef(null);
  const containerRef = useRef(null);
  const [ready, setReady] = useState(false);
  const [loadFailed, setLoadFailed] = useState(false);
  const [retryTick, setRetryTick] = useState(0);
  const onCredentialRef = useRef(onCredential);
  const onErrorRef = useRef(onError);
  onCredentialRef.current = onCredential;
  onErrorRef.current = onError;
  // F-01/F-13: mounted guard — no state update and no stale handler invocation after unmount.
  const mountedRef = useRef(true);
  useEffect(() => {
    mountedRef.current = true;
    return () => { mountedRef.current = false; };
  }, []);

  const isSignup = mode === 'signup';
  const label = isSignup ? 'Sign up with Google' : 'Sign in with Google';
  const dividerText = isSignup ? 'or create account with email' : 'or log in with email';

  useEffect(() => {
    if (!clientId) return undefined;
    let cancelled = false;
    let rafId = 0;
    setReady(false);
    setLoadFailed(false);

    loadGoogleIdentityScript()
      .then((google) => {
        if (cancelled || !mountedRef.current || !google?.accounts?.id) return;
        initGoogleIdentity(google, clientId, {
          // no stale credential callback affects an unmounted/cancelled view
          onCredential: (token) => { if (!cancelled && mountedRef.current) onCredentialRef.current?.(token); },
          onError: (msg) => { if (!cancelled && mountedRef.current) onErrorRef.current?.(msg); },
        });
        rafId = requestAnimationFrame(() => {
          if (cancelled || !mountedRef.current || !containerRef.current) return;
          const measured = Math.floor(wrapRef.current?.clientWidth || containerRef.current.clientWidth || 340);
          const width = Math.min(360, Math.max(240, measured));
          containerRef.current.innerHTML = '';
          google.accounts.id.renderButton(containerRef.current, {
            type: 'standard',
            theme: 'outline',
            size: 'large',
            shape: 'pill',
            text: isSignup ? 'signup_with' : 'signin_with',
            locale: 'en',
            width,
            logo_alignment: 'center',
          });
          if (cancelled || !mountedRef.current) return; // F-13: no state update after unmount
          setReady(true);
        });
      })
      .catch((err) => {
        if (cancelled || !mountedRef.current) return; // F-13: no state update / stale handler after unmount
        setLoadFailed(true);
        // message is a safe local string; never a token or third-party token content
        onErrorRef.current?.(err?.message || 'Could not initialize Google Sign-In.');
      });

    return () => { cancelled = true; if (rafId) cancelAnimationFrame(rafId); };
  }, [clientId, isSignup, retryTick]);

  // Safe-disabled: no client ID -> feature hidden entirely.
  if (!clientId) return null;

  const divider = (
    <div className="auth__divider" role="separator"><span>{dividerText}</span></div>
  );

  return (
    <div className={`auth__google${disabled ? ' auth__google--busy' : ''}`} aria-disabled={disabled || undefined}>
      {dividerPosition === 'top' && divider}
      <div ref={wrapRef} className="auth__google-wrap">
        {loadFailed ? (
          <button
            type="button"
            className="auth__google-fallback"
            disabled={disabled}
            onClick={() => { onErrorRef.current?.(''); setRetryTick((n) => n + 1); }}
            aria-label={`${label} (retry)`}
          >
            <GoogleLogo />
            <span>{label}</span>
          </button>
        ) : (
          <>
            {!ready && (
              <div className="auth__google-fallback auth__google-skeleton" aria-hidden="true" role="status" aria-label="Loading Google Sign-In…">
                <GoogleLogo />
                <span>{label}</span>
              </div>
            )}
            <div
              ref={containerRef}
              className={`auth__google-btn${ready ? '' : ' auth__google-btn--hidden'}`}
              aria-busy={!ready || disabled || undefined}
            />
          </>
        )}
      </div>
      {dividerPosition === 'bottom' && divider}
    </div>
  );
}
