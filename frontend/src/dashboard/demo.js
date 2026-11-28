// Sample data taken from the designs. Enabled with SETTINGS.demo = 'full' | 'trial' (see config.js); never persisted.
const d = (offsetDays) => new Date(Date.now() + offsetDays * 864e5).toISOString();

export function demoData(kind, session) {
  const full = kind !== 'trial';
  const base = {
    createdAt: d(-1),
    profile: { fullName: 'Ahmed Nabil', email: session?.email || 'ahmed.nabil@urbanova.io', role: 'Senior Urban Planner', company: 'Nabil Urban Systems', phone: '+971 50 284 9160', workspace: 'Nabil Urban Systems / Dubai', gender: 'male', recoveryEmail: 'ahmed.nabil@urbanova.io', photo: 'demo', updatedAt: '2026-09-28T10:32:00Z' },
    preferences: { language: 'en', units: 'metric', theme: 'light', timezone: 'Asia/Dubai', dateFormat: 'DD/MM/YYYY', updatedAt: '2026-09-28T10:32:00Z' },
    notifications: { email: true, analysisComplete: false, reportReady: true, weekly: true, product: true, updatedAt: '2026-09-28T10:32:00Z' },
    notificationsFeed: [{ id: 1, title: 'Report ready', text: 'Your PDF export is ready to download.', at: d(-0.1) }, { id: 2, title: 'Analysis complete', text: 'Urban heat simulation finished processing.', at: d(-1) }],
    security: { twoFA: false, sessions: [], history: [] },
  };
  if (!full) {
    return { ...base, plan: { id: 'starter', status: 'trial', trialEndsAt: '2026-11-15T00:00:00Z', nextPaymentAt: null, cancelAtPeriodEnd: false }, payment: null, invoices: [],
      usage: { projects: 0, analyses: 0, storageGb: 0, apiCalls: 0, reports: 0 }, team: [], integrations: {} };
  }
  return {
    ...base,
    plan: { id: 'professional', status: 'active', trialEndsAt: null, nextPaymentAt: '2026-11-15T00:00:00Z', cancelAtPeriodEnd: false },
    payment: { brand: 'Visa', last4: '4242', exp: '12/2028' },
    invoices: [
      { id: 'INV-2026-1108', date: '2026-11-08', amount: 149, status: 'Pending' }, { id: 'INV-2026-1015', date: '2026-10-15', amount: 149, status: 'Paid' },
      { id: 'INV-2026-0915', date: '2026-09-15', amount: 149, status: 'Paid' }, { id: 'INV-2026-0815', date: '2026-08-15', amount: 149, status: 'Failed' },
      { id: 'INV-2026-0715', date: '2026-07-15', amount: 149, status: 'Paid' },
    ],
    usage: { projects: 8, analyses: 24, storageGb: 2.4, apiCalls: 1240, reports: 12 },
    team: [
      { id: 't0', name: 'Ahmed Nabil', email: 'ahmed.nabil@urbanova.io', role: 'Admin', status: 'Active', owner: true },
      { id: 't1', name: 'Maya Chen', email: 'maya.chen@nabilurban.ae', role: 'Editor', status: 'Active' },
      { id: 't2', name: 'Omar Haddad', email: 'omar.haddad@nabilurban.ae', role: 'Editor', status: 'Active' },
      { id: 't3', name: 'Priya Raman', email: 'priya.raman@nabilurban.ae', role: 'Viewer', status: 'Active' },
      { id: 't4', name: 'Lina Mansour', email: 'lina.mansour@nabilurban.ae', role: 'Viewer', status: 'Pending' },
    ],
    integrations: { autodesk: { detail: 'Connected as ahmed.nabil' }, arcgis: { detail: 'Urban Planning GIS · 6 layers synced' }, drive: { detail: 'Nabil Urban Systems / Projects' } },
    security: { twoFA: false, lastVerified: '2026-09-30T00:00:00Z',
      sessions: [{ id: 's2', device: 'Edge on Windows', place: 'London, United Kingdom', when: 'Active 3 days ago', kind: 'desktop' }, { id: 's3', device: 'Urbanova for iPad', place: 'Abu Dhabi, United Arab Emirates', when: 'Active 2 hours ago', kind: 'tablet' }],
      history: [
        { at: 'Sep 30, 2026 · 09:14', place: 'Dubai, UAE', device: 'Chrome 129 · macOS', result: 'Successful' }, { at: 'Sep 29, 2026 · 18:42', place: 'Dubai, UAE', device: 'Urbanova · iPadOS', result: 'Successful' },
        { at: 'Sep 28, 2026 · 07:31', place: 'London, UK', device: 'Edge 128 · Windows', result: 'Successful' }, { at: 'Sep 26, 2026 · 03:08', place: 'Berlin, DE', device: 'Chrome 128 · Windows', result: 'Blocked' },
      ] },
  };
}
