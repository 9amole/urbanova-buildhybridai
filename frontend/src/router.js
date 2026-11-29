import { useSyncExternalStore } from 'react';

// Minimal hash router (no dependency, works from any folder / the API's wwwroot, no server fallback needed).
//   #/settings/<tab>   Settings & Subscription      #/dashboard   Dashboard
//   #/accept-invite?token=<token>                   Organization invitation acceptance
//   anything else → landing page
// Plain anchors such as #features keep scrolling the landing page.
const subscribe = (fn) => { addEventListener('hashchange', fn); return () => removeEventListener('hashchange', fn); };
export const useHash = () => useSyncExternalStore(subscribe, () => location.hash);
export const navigate = (to) => { if (location.hash !== to) location.hash = to; };
export function parseRoute(hash) {
  const raw = hash || '';
  const invite = /^#\/accept-invite(?:\?(.*))?$/.exec(raw);
  if (invite) {
    return { name: 'accept-invite', token: new URLSearchParams(invite[1] || '').get('token') || '' };
  }
  const demo = /^#\/demo(?:\/([\w-]+))?/.exec(raw);
  if (demo) return { name: 'demo', tab: demo[1] || 'summary', runId: new URLSearchParams(raw.split('?')[1] || '').get('run') || null };
  const det = /^#\/detective(?:\/([\w-]+))?/.exec(raw);
  if (det) {
    return { name: 'detective', sub: det[1] || 'workspace' };
  }
  const nasaMatch = /^#\/p\/([\w-]+)(?:\/([\w-]+))?/.exec(raw);
  if (nasaMatch) {
    return { name: 'dashboard', projectId: nasaMatch[1], tab: nasaMatch[2] || 'overview', workflowHash: raw };
  }
  const m = /^#\/(settings|dashboard)(?:\/([\w-]+))?(?:\/([\w-]+))?/.exec(raw);
  if (!m) return { name: 'landing' };
  return m[1] === 'dashboard'
    ? { name: 'dashboard', projectId: m[2] || null, tab: m[3] || null, runId: new URLSearchParams(raw.split('?')[1] || '').get('run') || null }
    : { name: 'settings', tab: m[2] || 'profile' };
}
