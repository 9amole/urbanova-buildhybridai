// Google Identity Services (GIS) loader for "Sign in with Google".
//
// The ONLY Google script loaded is https://accounts.google.com/gsi/client, a SINGLE time.
// Google rendered button (google.accounts.id.renderButton) — NOT One Tap:
//   - One Tap prompt is never invoked
//   - auto_select is never set (and disableAutoSelect is called on sign-out)
//   - no client secret; the only configured value is the public VITE_GOOGLE_CLIENT_ID
//   - no non-production mock; no Python; the credential goes only to .NET POST /api/auth/google
//   - the raw Google ID token is never stored or logged here.

const GSI_SCRIPT_SRC = 'https://accounts.google.com/gsi/client';

let gsiLoadPromise = null;
let initializedClientId = '';
let activeHandlers = { onCredential: null, onError: null };

/** Public Google OAuth 2.0 Web Client ID from VITE_GOOGLE_CLIENT_ID; '' when unset (feature hidden). */
export function getGoogleClientId(env = import.meta.env) {
  return String(env?.VITE_GOOGLE_CLIENT_ID || '').trim();
}

/**
 * Initialize GIS at most once per client ID. Callback routing always uses the LATEST handlers
 * (deterministic latest-handler behavior). NOT One Tap; auto_select is intentionally not set.
 */
export function initGoogleIdentity(google, clientId, { onCredential, onError }) {
  activeHandlers = { onCredential, onError };
  if (!google?.accounts?.id || !clientId) return;

  if (initializedClientId !== clientId) {
    google.accounts.id.initialize({
      client_id: clientId,
      callback: (response) => {
        if (response?.credential) {
          activeHandlers.onCredential?.(response.credential);
        } else {
          activeHandlers.onError?.('Google sign-in did not return a credential.');
        }
      },
      // NOT One Tap; auto_select deliberately NOT enabled.
    });
    initializedClientId = clientId;
  }
}

/** Test-only reset of module state. */
export function resetGoogleIdentityForTests() {
  gsiLoadPromise = null;
  initializedClientId = '';
  activeHandlers = { onCredential: null, onError: null };
}

/**
 * Load the Google Identity Services script exactly once. Concurrent callers share one promise.
 * A failed load clears state + removes the broken node so a later call can RETRY. No duplicate
 * <script> tags. Rejects safely outside a browser.
 *
 * F-01 testability: `document` / `window` are injectable (default to the real browser globals).
 * `options.document`, `options.window`. No production browser dependency is added; production
 * callers pass nothing. The ONLY side effect is appending the single Google GIS script node;
 * the Google credential is never written to storage, URL or console here.
 */
export function loadGoogleIdentityScript(options = {}) {
  const document = options.document ?? (typeof globalThis.document !== 'undefined' ? globalThis.document : undefined);
  const window = options.window ?? (typeof globalThis.window !== 'undefined' ? globalThis.window : undefined);
  if (!document || !window) {
    return Promise.reject(new Error('Google Sign-In requires a browser environment.'));
  }
  if (window.google?.accounts?.id) return Promise.resolve(window.google);
  if (gsiLoadPromise) return gsiLoadPromise;

  gsiLoadPromise = new Promise((resolve, reject) => {
    const existing = document.querySelector(`script[src="${GSI_SCRIPT_SRC}"]`);
    if (existing) {
      const state = existing.dataset?.gsiState;
      if (state === 'error' || (state === 'loaded' && !window.google?.accounts?.id)) {
        existing.remove();
      } else {
        existing.addEventListener('load', () => {
          existing.dataset.gsiState = 'loaded';
          if (window.google?.accounts?.id) resolve(window.google);
          else { gsiLoadPromise = null; reject(new Error('Google Sign-In SDK initialized without accounts API.')); }
        }, { once: true });
        existing.addEventListener('error', () => {
          existing.dataset.gsiState = 'error';
          gsiLoadPromise = null;
          reject(new Error('Could not load Google Sign-In script.'));
        }, { once: true });
        return;
      }
    }

    const script = document.createElement('script');
    script.src = GSI_SCRIPT_SRC;
    script.async = true;
    script.defer = true;
    script.dataset.gsiState = 'loading';
    script.onload = () => {
      script.dataset.gsiState = 'loaded';
      if (window.google?.accounts?.id) resolve(window.google);
      else { gsiLoadPromise = null; reject(new Error('Google Sign-In SDK initialized without accounts API.')); }
    };
    script.onerror = () => {
      script.dataset.gsiState = 'error';
      gsiLoadPromise = null;
      reject(new Error('Could not load Google Sign-In. Check your network connection.'));
    };
    document.head.appendChild(script);
  });

  return gsiLoadPromise;
}
