/**
 * Urbanova frontend configuration.
 * Loaded before js/api.js and js/auth.js — no logic here, values only.
 */
window.URBANOVA_CONFIG = {
  /**
   * Base URL of the Urbanova REST API.
   *   null  → auto-detect (default):
   *             · page served by the API itself        → same origin
   *             · page on localhost via a static server → devApiBaseUrl
   *             · page on any other host               → same origin
   *   ''    → force same origin (site + API behind one host / reverse proxy)
   *   'https://api.example.com' → pin an explicit API host
   */
  apiBaseUrl: null,

  /** Local development API (see backend/README + src/Urbanova.Api/Properties/launchSettings.json). */
  devApiBaseUrl: 'http://localhost:5202',

  /** localStorage key holding the persisted session (access + refresh token pair). */
  sessionStorageKey: 'urbanova.session',

  /** Abort a request after this long so the UI cannot hang forever. */
  requestTimeoutMs: 20000,
};
