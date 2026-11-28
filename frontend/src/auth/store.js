import { useSyncExternalStore } from 'react';

// Tiny external store: which auth screen is open + the small confirmation toast.
// view: null | 'login' | 'register' | 'company' | 'verify' | 'reset'
let state = { view: null, toast: '' };
const subs = new Set();
const set = (patch) => { state = { ...state, ...patch }; subs.forEach((fn) => fn()); };
const subscribe = (fn) => { subs.add(fn); return () => subs.delete(fn); };

export const useAuthUI = () => useSyncExternalStore(subscribe, () => state);
export const setView = (view) => set({ view });
/** Opens the auth popup for 'login'; anything else ('create-account', 'trial') opens Create Account. */
export const openAuth = (key = 'create-account') => set({ view: key === 'login' ? 'login' : 'register' });
export const closeAuth = () => { if (state.view !== null) set({ view: null }); };

let timer;
export const notify = (message) => { set({ toast: message }); clearTimeout(timer); timer = setTimeout(() => set({ toast: '' }), 4500); };
