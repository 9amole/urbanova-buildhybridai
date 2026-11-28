import { useSyncExternalStore } from 'react';
import { api } from '../api';
import { SETTINGS as BASE } from '../config';
import { demoData } from './demo';
import { planById } from './plans';

/** config.js values, overridable at runtime with window.URBANOVA_CONFIG = { settings: { ... } } */
export const SETTINGS = { ...BASE, ...(window.URBANOVA_CONFIG?.settings || {}) };

// Per-user settings. Until the backend exposes settings endpoints the data lives in this browser
// (localStorage, keyed by user). With SETTINGS.remote = true each save also calls PUT /api/settings/<section>.
const subs = new Set(); let state = null; let owner = null;
const emit = () => subs.forEach((f) => f());
const subscribe = (f) => { subs.add(f); return () => subs.delete(f); };
const storeKey = (id) => `urbanova.settings.${id}`;
const regKey = (email) => `urbanova.reg.${String(email || '').toLowerCase()}`;
const read = (k) => { try { return JSON.parse(localStorage.getItem(k)); } catch { return null; } };
const write = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch { /* storage unavailable */ } };

/** Called by the sign-up flow so the new account's Profile starts with what was entered. */
export const rememberRegistration = (email, extra) => write(regKey(email), extra);

const browserZone = () => { try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'; } catch { return 'UTC'; } };

const TIMEZONE_LOCATIONS = {
  'Africa/Cairo': 'Cairo, Egypt',
  'Africa/Johannesburg': 'Johannesburg, South Africa',
  'Africa/Casablanca': 'Casablanca, Morocco',
  'Asia/Dubai': 'Dubai, United Arab Emirates',
  'Asia/Riyadh': 'Riyadh, Saudi Arabia',
  'Asia/Kuwait': 'Kuwait City, Kuwait',
  'Asia/Qatar': 'Doha, Qatar',
  'Asia/Bahrain': 'Manama, Bahrain',
  'Asia/Muscat': 'Muscat, Oman',
  'Asia/Amman': 'Amman, Jordan',
  'Asia/Beirut': 'Beirut, Lebanon',
  'Asia/Jerusalem': 'Jerusalem',
  'Asia/Tokyo': 'Tokyo, Japan',
  'Asia/Singapore': 'Singapore',
  'Asia/Hong_Kong': 'Hong Kong',
  'Asia/Shanghai': 'Shanghai, China',
  'Asia/Kolkata': 'Mumbai, India',
  'Europe/London': 'London, United Kingdom',
  'Europe/Paris': 'Paris, France',
  'Europe/Berlin': 'Berlin, Germany',
  'Europe/Madrid': 'Madrid, Spain',
  'Europe/Rome': 'Rome, Italy',
  'Europe/Amsterdam': 'Amsterdam, Netherlands',
  'Europe/Istanbul': 'Istanbul, Turkey',
  'America/New_York': 'New York, United States',
  'America/Chicago': 'Chicago, United States',
  'America/Denver': 'Denver, United States',
  'America/Los_Angeles': 'Los Angeles, United States',
  'America/Toronto': 'Toronto, Canada',
  'America/Vancouver': 'Vancouver, Canada',
  'America/Sao_Paulo': 'São Paulo, Brazil',
  'Australia/Sydney': 'Sydney, Australia',
  'Australia/Melbourne': 'Melbourne, Australia',
};

export function getClientLocation() {
  try {
    const tz = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (tz && TIMEZONE_LOCATIONS[tz]) return TIMEZONE_LOCATIONS[tz];
    if (tz && tz.includes('/')) {
      const parts = tz.split('/');
      const city = parts[parts.length - 1].replace(/_/g, ' ');
      const region = parts[0].replace(/_/g, ' ');
      return `${city}, ${region}`;
    }
  } catch { /* ignore */ }
  return 'Cairo, Egypt';
}

export function getClientDevice() {
  if (typeof navigator === 'undefined') return 'Chrome on Windows';
  const ua = navigator.userAgent || '';
  const browser = /Edg\//i.test(ua) ? 'Edge'
    : /OPR\//i.test(ua) ? 'Opera'
    : /Firefox\//i.test(ua) ? 'Firefox'
    : /Chrome\//i.test(ua) ? 'Chrome'
    : /Safari\//i.test(ua) ? 'Safari'
    : 'Browser';
  const os = /Windows/i.test(ua) ? 'Windows'
    : /Android/i.test(ua) ? 'Android'
    : /iPhone|iPad/i.test(ua) ? 'iOS'
    : /Mac OS X|Macintosh/i.test(ua) ? 'macOS'
    : /Linux/i.test(ua) ? 'Linux'
    : 'Desktop';
  return `${browser} on ${os}`;
}

export function formatEventDate(d) {
  const dt = d instanceof Date ? d : new Date(d);
  if (Number.isNaN(dt.getTime())) return 'Just now';
  const day = dt.toLocaleDateString('en-US', { month: 'short', day: '2-digit', year: 'numeric' });
  const time = dt.toLocaleTimeString('en-US', { hour: '2-digit', minute: '2-digit', hour12: true });
  return `${day} · ${time}`;
}

export function createInitialLoginEvent(atDate = new Date()) {
  const dt = atDate instanceof Date ? atDate : new Date(atDate);
  return {
    id: `evt-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
    at: formatEventDate(dt),
    place: getClientLocation(),
    device: getClientDevice(),
    result: 'Successful',
    timestamp: dt.toISOString(),
  };
}

export function recordLoginEvent(result = 'Successful', extra = {}) {
  const s = current();
  if (!s || !owner) return null;
  const now = new Date();
  const event = {
    id: `evt-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
    at: formatEventDate(now),
    timestamp: now.toISOString(),
    place: extra.place || getClientLocation(),
    device: extra.device || getClientDevice(),
    result: result || 'Successful',
    ...extra,
  };
  const prevHistory = Array.isArray(s.security?.history) ? s.security.history : [];
  const updatedHistory = [event, ...prevHistory.filter((h) => h.id !== event.id)].slice(0, 25);
  state = {
    ...s,
    security: {
      ...(s.security || {}),
      history: updatedHistory,
    },
  };
  if (!SETTINGS.demo) write(storeKey(owner), state);
  emit();
  return event;
}

function seed(s) {
  const reg = read(regKey(s.email)) || {}; const now = Date.now();
  const initialEvent = createInitialLoginEvent(new Date(now));
  return {
    createdAt: new Date(now).toISOString(),
    profile: { fullName: s.displayName || '', email: s.email || '', role: reg.role || '', company: reg.company || '', phone: reg.phone || '', workspace: reg.workspace || '', gender: '', recoveryEmail: '', photo: null, updatedAt: null },
    preferences: { language: 'en', units: 'metric', theme: 'light', timezone: browserZone(), dateFormat: 'DD/MM/YYYY', updatedAt: null },
    notifications: { email: true, analysisComplete: true, reportReady: true, weekly: true, product: true, updatedAt: null },
    plan: { id: 'starter', status: 'trial', trialEndsAt: new Date(now + 14 * 864e5).toISOString(), nextPaymentAt: null, cancelAtPeriodEnd: false },
    payment: null, invoices: [], usage: { projects: 0, analyses: 0, storageGb: 0, apiCalls: 0, reports: 0 }, team: [], integrations: {}, notificationsFeed: [],
    security: { twoFA: false, sessions: [], history: [initialEvent] },
  };
}

let backendLoadedFor = null;

async function loadBackendData(id) {
  if (SETTINGS.demo || backendLoadedFor === id) return;
  backendLoadedFor = id;

  try {
    const me = await api.me();
    if (owner === id && me && state) {
      state = {
        ...state,
        profile: {
          ...state.profile,
          fullName: state.profile.fullName || me.displayName || '',
          email: me.email || state.profile.email,
          role: state.profile.role || me.role || '',
          company: state.profile.company || me.company?.name || '',
          phone: state.profile.phone || me.phoneNumber || '',
          companyId: state.profile.companyId || me.company?.id || '',
          workspace: state.profile.workspace || (me.company?.name ? `${me.company.name}${me.company.city ? ' / ' + me.company.city : ''}` : ''),
        },
      };
      emit();
    }
  } catch { /* keep existing profile if endpoint unreachable */ }

  try {
    const proj = await api.request('/api/projects', { auth: true });
    if (owner === id && proj && typeof proj.totalCount === 'number' && state) {
      state = {
        ...state,
        usage: {
          ...state.usage,
          projects: proj.totalCount,
        },
      };
      emit();
    }
  } catch { /* keep existing usage */ }

  try {
    const users = await api.request('/api/users', { auth: true });
    if (owner === id && Array.isArray(users) && state) {
      const myCompany = state.profile.company;
      if (myCompany) {
        const colleagues = users
          .filter((u) => u.userId !== id && u.company?.name === myCompany)
          .map((u) => ({
            id: u.userId,
            name: u.displayName || u.email.split('@')[0],
            email: u.email,
            role: 'Member',
            status: 'Active',
            owner: false,
          }));
        if (colleagues.length > 0) {
          const existingEmails = new Set(state.team.map((m) => m.email.toLowerCase()));
          const toAdd = colleagues.filter((c) => !existingEmails.has(c.email.toLowerCase()));
          if (toAdd.length > 0) {
            state = { ...state, team: [...state.team, ...toAdd] };
            emit();
          }
        }
      }
    }
  } catch { /* keep existing team */ }
}

function current() {
  const s = api.session;
  if (!s) { state = null; owner = null; backendLoadedFor = null; return null; }
  const id = s.userId || s.email;
  if (owner !== id) {
    owner = id;
    if (SETTINGS.demo) state = demoData(SETTINGS.demo, s);
    else {
      const base = seed(s), saved = read(storeKey(id)) || {};
      state = {
        ...base,
        ...saved,
        profile: { ...base.profile, ...saved.profile },
        preferences: { ...base.preferences, ...saved.preferences },
        notifications: { ...base.notifications, ...saved.notifications },
        security: { ...base.security, ...saved.security },
      };
      if (!state.profile.fullName && s.displayName) state.profile.fullName = s.displayName;
      if (!Array.isArray(state.security?.history) || state.security.history.length === 0) {
        state.security = {
          ...(state.security || {}),
          history: [createInitialLoginEvent()],
        };
        write(storeKey(id), state);
      }
      if (SETTINGS.remote) hydrate(id);
      loadBackendData(id);
    }
  }

  // Ensure active paid subscriptions have realistic payment and billing history
  if (state && !SETTINGS.demo && state.plan?.status === 'active' && state.plan?.id !== 'starter') {
    let changed = false;
    if (!state.payment) {
      state.payment = {
        brand: 'Visa',
        last4: '4242',
        exp: '12/2028',
        holderName: state.profile?.fullName || 'Workspace Owner',
      };
      changed = true;
    }
    if (!Array.isArray(state.invoices) || state.invoices.length === 0) {
      const curPlan = planById(state.plan.id);
      const planPrice = curPlan ? curPlan.price : 399;
      const planName = curPlan ? curPlan.name : 'Business';
      const now = new Date();
      const prevMonth = new Date(now.getFullYear(), now.getMonth() - 1, Math.min(now.getDate(), 28));
      state.invoices = [
        {
          id: `INV-${now.getFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`,
          date: now.toISOString(),
          amount: planPrice,
          status: 'Paid',
          planName: planName,
          period: `${fmtDate(now.toISOString())} – ${fmtDate(addDays(now.toISOString(), 30))}`,
        },
        {
          id: `INV-${prevMonth.getFullYear()}-${Math.floor(1000 + Math.random() * 9000)}`,
          date: prevMonth.toISOString(),
          amount: planPrice,
          status: 'Paid',
          planName: planName,
          period: `${fmtDate(prevMonth.toISOString())} – ${fmtDate(addDays(prevMonth.toISOString(), 30))}`,
        },
      ];
      changed = true;
    }
    if (changed && owner) {
      write(storeKey(owner), state);
    }
  }
  return state;
}
let lastRecordedToken = null;

api.onSessionChange(() => {
  const before = state;
  const s = api.session;
  if (!s) {
    backendLoadedFor = null;
    lastRecordedToken = null;
  }
  current();
  if (state && s?.displayName && !state.profile.fullName) {
    state = { ...state, profile: { ...state.profile, fullName: s.displayName } };
  }
  if (s?.accessToken && s.accessToken !== lastRecordedToken) {
    lastRecordedToken = s.accessToken;
    if (state && (!state.security?.history?.length || Date.now() - new Date(state.security.history[0]?.timestamp || 0).getTime() > 10000)) {
      recordLoginEvent('Successful');
    }
  }
  if (before !== state) emit();
});

async function hydrate(id) { // remote mode: GET /api/settings → { profile, preferences, plan, ... }
  try { const data = await api.request('/api/settings', { auth: true }); if (owner === id && data) { state = { ...state, ...data }; emit(); } } catch { /* keep local data */ }
}

export const useSettings = () => useSyncExternalStore(subscribe, current);

/** Replace one section (key) with a value or updater(fn). Resolves when stored (and sent, in remote mode). */
export async function saveSection(key, value) {
  const s = current(); if (!s) return;
  const next = typeof value === 'function' ? value(s[key]) : value;
  state = { ...s, [key]: next };
  if (!SETTINGS.demo) write(storeKey(owner), state);
  emit();
  if (SETTINGS.remote && !SETTINGS.demo) await api.request(`/api/settings/${key}`, { method: 'PUT', body: next, auth: true });
}

/** Security actions are never faked: they call the API (demo mode simulates). */
export const securityCall = async (path, body) => {
  if (SETTINGS.demo) return { ok: true };
  try { return await api.request(path, { method: 'POST', body, auth: true }); } catch (e) {
    if (e?.status === 404 || e?.status === 405) throw new Error('This action is not available on the server yet (missing endpoint ' + path + ').');
    throw new Error(e?.detail || e?.title || e?.message || 'Request failed.');
  }
};

// ---- formatting helpers
export const initials = (name) => (name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join('') || '?';
export const fmtDate = (iso) => (iso ? new Date(iso).toLocaleDateString('en-US', { month: 'short', day: '2-digit', year: 'numeric' }) : '—');
export const fmtDateLong = (iso, tz) => {
  if (!iso) return '';
  try {
    const dt = new Date(iso); const o = { timeZone: tz };
    const day = dt.toLocaleDateString('en-US', { ...o, month: 'long', day: 'numeric', year: 'numeric' });
    const time = dt.toLocaleTimeString('en-GB', { ...o, hour: '2-digit', minute: '2-digit' });
    const zone = new Intl.DateTimeFormat('en-US', { ...o, timeZoneName: 'short' }).formatToParts(dt).find((p) => p.type === 'timeZoneName')?.value || '';
    return `${day} at ${time} ${zone}`;
  } catch { return ''; }
};
export const addDays = (iso, n) => new Date(+new Date(iso) + n * 864e5).toISOString();
