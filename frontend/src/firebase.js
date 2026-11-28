// Firebase for the #BuildHybridAI edition: App Check (required by Firebase AI Logic), AI Logic, Remote Config.
// The web config is public by design; App Check is what protects the Gemini API from other callers.
import { initializeApp } from 'firebase/app';
import { initializeAppCheck, ReCaptchaEnterpriseProvider } from 'firebase/app-check';
import { getAI, GoogleAIBackend } from 'firebase/ai';
import { getRemoteConfig, fetchAndActivate, getValue } from 'firebase/remote-config';

const env = import.meta.env;
const config = {
  apiKey: env.VITE_FIREBASE_API_KEY,
  authDomain: env.VITE_FIREBASE_AUTH_DOMAIN,
  projectId: env.VITE_FIREBASE_PROJECT_ID,
  storageBucket: env.VITE_FIREBASE_STORAGE_BUCKET,
  messagingSenderId: env.VITE_FIREBASE_MESSAGING_SENDER_ID,
  appId: env.VITE_FIREBASE_APP_ID,
};

export const firebaseConfigured = Boolean(config.apiKey && config.projectId && config.appId);
const siteKey = env.VITE_RECAPTCHA_ENTERPRISE_KEY;
// Debug provider only in `npm run dev`: the token it prints is registered in the console and never committed.
const debugAppCheck = Boolean(env.DEV);

export const app = firebaseConfigured ? initializeApp(config) : null;

export let appCheckState = 'off';
if (app) {
  if (debugAppCheck) self.FIREBASE_APPCHECK_DEBUG_TOKEN = true;
  if (debugAppCheck || siteKey) {
    initializeAppCheck(app, {
      provider: new ReCaptchaEnterpriseProvider(siteKey || 'debug-provider-in-use'),
      isTokenAutoRefreshEnabled: true,
    });
    appCheckState = debugAppCheck ? 'debug' : 'recaptcha';
  } else {
    appCheckState = 'missing-site-key';
  }
}

export const ai = app ? getAI(app, { backend: new GoogleAIBackend() }) : null;

// Remote Config: lets us change the cloud model and routing without a new release.
const DEFAULTS = {
  cloud_model: 'gemini-3.5-flash-lite',
  confidential_default: true,
  cloud_char_threshold: 12000,
};
let remoteConfig = null;
let remoteReady = null;
export function settings() {
  if (!app) return Promise.resolve({ ...DEFAULTS });
  if (!remoteReady) {
    remoteConfig = getRemoteConfig(app);
    remoteConfig.settings.minimumFetchIntervalMillis = 10 * 60 * 1000;
    remoteConfig.defaultConfig = DEFAULTS;
    remoteReady = fetchAndActivate(remoteConfig).catch(() => false);
  }
  return remoteReady.then(() => ({
    cloud_model: getValue(remoteConfig, 'cloud_model').asString() || DEFAULTS.cloud_model,
    confidential_default: getValue(remoteConfig, 'confidential_default').asBoolean(),
    cloud_char_threshold: getValue(remoteConfig, 'cloud_char_threshold').asNumber() || DEFAULTS.cloud_char_threshold,
  }));
}
