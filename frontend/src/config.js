// Button destinations for anchors without a dedicated handler. The Create account /
// Log in / Start Free Trial entry points are handled by the auth integration
// (src/auth.jsx) and open a dialog instead of navigating, so the '#' placeholders
// below are never followed. Any other route key keeps its ROUTES[route] href.
export const ROUTES = { trial: '#', 'create-account': '#', login: '#' };

// API connection — values only, no logic (see README).
//   baseUrl: null → auto: same origin when the page is served by the API host,
//            otherwise devBaseUrl while the page runs on localhost; '' pins the
//            same origin; or set a full origin, e.g. 'https://api.urbanova.example'.
export const API = {
  baseUrl: (typeof import.meta !== 'undefined' && import.meta.env?.VITE_API_URL) || null,
  devBaseUrl: 'http://localhost:5202',
  sessionKey: 'urbanova.session',
  timeoutMs: 20000,
};

// PR-1A: no direct browser-to-engine endpoint. The raw AI surface is quarantined; results must
// reach the browser through the .NET API only, so this stays null until that route exists.
export const AI = {
  baseUrl: null,
};

// Settings & Subscription pages (src/dashboard).
//   remote:        true → each save also calls PUT /api/settings/<section> and GET /api/settings is loaded on sign-in.
//   previewNotice: false → settings are persisted remotely on the backend.
//   demo:          false | 'full' | 'trial' → fills the pages with the sample data from the designs (never saved).
export const SETTINGS = { remote: true, previewNotice: false, demo: false };
