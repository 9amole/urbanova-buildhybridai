// Framework-free Google-credential handler factory (F-13, testable; no DOM framework needed).
//
// Single-flight + MOUNTED/CANCELLED guard: no stale credential callback affects an unmounted
// view; the mounted/cancelled guard covers BOTH the busy setter (setGBusy) AND error setters.
// The Google credential is forwarded ONCE to `onGoogleLogin`; never stored/logged/sent elsewhere.
// Existing login/signup behavior is unchanged when `isMounted` returns true.

export function createGoogleCredentialHandler({
  onGoogleLogin,        // (args) => Promise — Urbanova login (e.g. api.googleLogin via parent)
  setGBusy,             // (bool) => void — busy state setter
  setError,             // (msg) => void — error setter
  clearError,           // () => void — clear error before attempt
  isMounted,            // () => boolean — mounted/cancelled guard
  getRemember = () => true,
  busyRef,              // { current: boolean } — deterministic single-flight
  errorMessage = 'Google sign-in failed.',
} = {}) {
  return async function handleGoogleCredential(idToken) {
    const mounted = () => (isMounted ? isMounted() : true);
    if (!mounted()) return;                 // no stale credential callback on an unmounted view
    if (busyRef?.current) return;           // deterministic single-flight
    if (busyRef) busyRef.current = true;

    if (mounted()) { clearError?.(); setGBusy?.(true); }
    try {
      await onGoogleLogin?.({ idToken, remember: getRemember() });
    } catch (x) {
      if (mounted()) setError?.(x?.message || errorMessage); // no error setter after unmount
    } finally {
      if (busyRef) busyRef.current = false;
      if (mounted()) setGBusy?.(false);      // F-13: never call setGBusy after unmount/cancellation
    }
  };
}
