/**
 * Auth popups (Create Account → Verify email, Log in, Forgot password → Reset Password),
 * connected to the Urbanova API through ../api.js.
 * Public surface used by the rest of the app: openAuth, closeAuth, useAuthSession, AuthLayer.
 */
import { useSyncExternalStore } from 'react';
import { api } from '../api';

export { openAuth, closeAuth } from './store';
export { default as AuthLayer } from './AuthLayer';

/** Current API session (null when signed out); re-renders on sign-in / sign-out. */
export function useAuthSession() {
  return useSyncExternalStore(api.onSessionChange, () => api.session);
}
