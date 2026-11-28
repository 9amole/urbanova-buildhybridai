import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../api';
import { navigate } from '../router';
import { openAuth, useAuthSession } from './index';

const ROLE_NAMES = ['Member', 'Admin', 'Owner'];

const message = (err) =>
  (err instanceof ApiError
    ? err.detail || err.title || 'This invitation could not be accepted.'
    : 'This invitation could not be accepted. Check your connection and try again.');

/**
 * Standalone page for the link in an organization invitation email
 * (#/accept-invite?token=…). Accepting requires a signed-in session whose email
 * matches the invitation; the backend enforces that check, the page only guides
 * the user to sign in first.
 */
export default function AcceptInvite({ token }) {
  const session = useAuthSession();
  const [state, setState] = useState({ status: 'idle', message: '' });
  const [attempt, setAttempt] = useState(0);
  // StrictMode mounts effects twice: cache the in-flight request per
  // (token, account, attempt) so both effect runs observe the same result.
  const cache = useRef({ key: null, promise: null });

  useEffect(() => {
    if (!token) {
      setState({
        status: 'error',
        message: 'This invitation link is missing its token. Ask an administrator to resend the invitation.',
      });
      return;
    }
    if (!session) {
      cache.current = { key: null, promise: null };
      setState({ status: 'signed-out' });
      return;
    }

    const key = `${token}|${session.userId || session.email}|${attempt}`;
    if (cache.current.key !== key) {
      cache.current = { key, promise: api.acceptInvitation(token) };
      setState({ status: 'accepting' });
    }

    let cancelled = false;
    cache.current.promise
      .then((member) => { if (!cancelled) setState({ status: 'accepted', member }); })
      .catch((err) => {
        if (cancelled) return;
        setState({ status: 'error', message: message(err), statusCode: err instanceof ApiError ? err.status : 0 });
      });
    return () => { cancelled = true; };
  }, [token, session, attempt]);

  const retry = () => {
    cache.current = { key: null, promise: null };
    setState({ status: 'accepting' });
    setAttempt((n) => n + 1);
  };

  const signIn = () => openAuth('login');
  const register = () => openAuth('register');
  const switchAccount = () => { api.signOut(); openAuth('login'); };

  return (
    <main className="invite">
      <header className="invite__top">
        <a className="invite__brand" href="#/">Urbanova</a>
      </header>

      <section className="invite__card" aria-live="polite">
        <span className="invite__eyebrow">Organization invitation</span>

        {state.status === 'signed-out' && (
          <>
            <h1>Sign in to accept</h1>
            <p>
              This invitation is linked to a specific email address. Sign in with that account,
              or create it first, then open the invitation link again.
            </p>
            <div className="invite__actions">
              <button type="button" className="btn btn--navy" onClick={signIn}>Log in</button>
              <button type="button" className="btn btn--line" onClick={register}>Create account</button>
            </div>
            <button type="button" className="invite__link" onClick={() => navigate('#/')}>
              Back to the website
            </button>
          </>
        )}

        {(state.status === 'idle' || state.status === 'accepting') && (
          <>
            <h1>Joining the organization…</h1>
            <p>We are verifying your invitation. This only takes a moment.</p>
            <div className="invite__spinner" role="status" aria-label="Accepting invitation" />
          </>
        )}

        {state.status === 'accepted' && (
          <>
            <h1>You’re in</h1>
            <p>
              You joined the organization as{' '}
              <strong>{ROLE_NAMES[state.member?.role] ?? 'Member'}</strong>
              {state.member?.email ? <> with <strong>{state.member.email}</strong></> : null}.
              An organization administrator can grant access to individual projects.
            </p>
            <div className="invite__actions">
              <button type="button" className="btn btn--navy" onClick={() => navigate('#/dashboard')}>
                Go to dashboard
              </button>
              <button type="button" className="btn btn--line" onClick={() => navigate('#/settings/team')}>
                Open team settings
              </button>
            </div>
          </>
        )}

        {state.status === 'error' && (
          <>
            <h1>Invitation not accepted</h1>
            <p>{state.message}</p>
            <div className="invite__actions">
              {state.statusCode === 403 && (
                <button type="button" className="btn btn--navy" onClick={switchAccount}>
                  Sign in with another account
                </button>
              )}
              <button type="button" className="btn btn--line" onClick={retry}>Try again</button>
            </div>
            <button type="button" className="invite__link" onClick={() => navigate('#/')}>
              Back to the website
            </button>
          </>
        )}
      </section>

      <footer className="invite__foot">Copyright © 2026 Urbanova</footer>
    </main>
  );
}
