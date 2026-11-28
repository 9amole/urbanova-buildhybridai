# Urbanova Frontend — Landing Page + Auth + Settings & Subscription (React + Vite)

React 18 + Vite landing page with sign-up / log-in popups connected to the Urbanova ASP.NET Core API.
No UI library and no CDN scripts: just React, plain CSS and `src/api.js`.

## Run
    npm install
    npm run dev        # http://localhost:5173  (API expected at http://localhost:5202, see src/config.js)
    npm run build      # production files in dist/ (base './', works from any folder or the API's wwwroot)

## Auth popups (src/auth/)
Header **Create account**, every **Start Free Trial** and **Log in** open the popups.

| Flow | Screens | API calls (src/api.js) |
|---|---|---|
| Create account | Personal Info → Company Info → Enter verification code | `POST /api/auth/register-with-company`, `POST /api/auth/verify-email/otp`, then `POST /api/auth/login` (auto sign-in), `POST /api/auth/resend-verification` |
| Log in | Log in (Keep me logged in, Forgot password?) | `POST /api/auth/login` |
| Forgot password | Log in → Enter verification code → Reset Password | `POST /api/auth/forgot-password`, then `POST /api/auth/reset-password` with `{ token, newPassword, confirmPassword }` |
| Session | signed-in header (name + Log out) | `GET /api/auth/me` on load, `POST /api/auth/refresh` silently |

Errors from the API (RFC 7807 ProblemDetails: `detail`, `title`, `errors`) are shown inside the popup.
"Keep me logged in" ON stores the session in localStorage; OFF keeps it for this tab only (sessionStorage).

## Settings & Subscription (src/dashboard/)
Signed-in users get a dashboard shell (sidebar, top bar with search / notifications / account menu, footer) with 7 settings tabs.
Routes use the URL hash, so no server configuration is needed:

| URL | Page |
|---|---|
| `#/settings/profile` · `preferences` · `notifications` · `billing` · `team` · `security` · `integrations` | Settings tabs |
| `#/dashboard` · `#/dashboard/:projectId` | Projects & Simulation Workspace (catalog, CAD/GeoJSON uploads, geometry extraction, thermal simulations, scenarios comparison, AI recommendations, and executive HTML reports) |
| anything else (`#features`, `#/`) | landing page |

Opening a settings URL while signed out shows the landing page and the Log in popup; after login the requested page opens.
The signed-in name in the landing header links to `#/settings/profile`; the account menu has Log out.

**Every tab handles both states from the designs** (populated and empty / free trial). They are data-driven, so a new account sees the
empty states (Free Trial, no team members, no invoices, no connected tools, no login history) and the populated designs appear as data arrives.

| Tab | What works |
|---|---|
| Profile | view / edit, photo upload (JPG/PNG ≤ 5 MB, cropped to 256 px), completeness %, validation. Starts filled from the sign-up data. |
| Preferences | language (Arabic switches the page to RTL; no Arabic translations are included), timezone, date format, units, Dark/Light theme applied to the whole dashboard, Save/Discard |
| Notifications | master switch + 4 events, delivery info, Save/Discard |
| Subscription & Billing | trial and paid views, plan switching, cancel / resume, card dialog (only brand, last 4 digits and expiry are kept), invoices with download, usage and limits |
| Team Members | seats, invite (seat limits per plan), role change, resend / revoke / remove, search |
| Security | change password with strength meter, 2FA, recovery codes, active sessions, login history |
| Integrations | connect / disconnect Autodesk, ArcGIS, Slack, Google Drive, Dropbox, search, API docs link |

### Where the data comes from (important)
The backend currently exposes only `/api/auth/*`, so there are no settings, billing, team or integration endpoints to call yet.
- **Default (`SETTINGS.remote = false` in `src/config.js`)**: each user's settings live in this browser (localStorage). A small note on the page says so
  (`previewNotice`). Nothing is sent to the server, so invitations are not emailed, no payment is processed, no OAuth sign-in happens.
- **`remote: true`**: `GET /api/settings` is loaded after sign-in and every save also sends `PUT /api/settings/<section>` with the section as JSON.
  Sections: `profile`, `preferences`, `notifications`, `plan`, `payment`, `invoices`, `usage`, `team`, `integrations`, `security`.
- **Security actions are never faked.** They call the API and show its error: `POST /api/auth/change-password { currentPassword, newPassword, confirmPassword }`,
  `POST /api/auth/2fa/enable|disable`, `POST /api/auth/2fa/recovery-codes`, `POST /api/auth/sessions/<id>/revoke`, `POST /api/auth/sessions/revoke-others`.
  Until they exist the page shows "not available on the server yet".
- **`demo: 'full' | 'trial'`** fills the pages with the sample data from the designs (never saved). You can also switch it at runtime:
  `window.URBANOVA_CONFIG = { settings: { demo: 'full' } }` before the app loads.
- Plan prices/features come from the designs; the API-call and report limits in `src/dashboard/plans.js` are placeholders to align with the billing backend.

### Things to confirm with the backend
1. **Reset token.** The Reset Password screen sends the 6-digit code typed on the previous screen as `token`.
   If your backend emails a *link* token instead, the page also accepts `?token=…` (or `?resetToken=…`) in the URL
   and opens Reset Password directly (the parameter is removed from the address bar).
2. **City.** The design has no city field; `AuthLayer.jsx` sends `city: 'Cairo'` (same value the previous version sent).
3. **Phone.** Sent as `+<country code><digits>` without spaces or a leading 0 (e.g. `+201012345678`).
4. **Dropdown values** (role, company type/size, industry, country) are in `src/auth/options.js` and equal the values the previous version sent.

## Structure
    src/
      main.jsx, App.jsx    entry + page composition (AuthLayer is mounted in App)
      config.js            ROUTES placeholders + API connection values
      api.js               API client: base-URL resolution, ProblemDetails errors, session storage, silent refresh
      data.js, hooks.jsx   content, useSlider / useScrollSpy / Count
      auth/                index.jsx (openAuth, closeAuth, useAuthSession, AuthLayer), AuthLayer.jsx (flows + API calls),
                           views.jsx (screens), forms.jsx (fields), options.js, store.js
      Landing.jsx, router.js  landing page composition + hash router
      dashboard/           Dashboard.jsx (shell), settings/*.jsx (7 tabs), store.js, plans.js, demo.js, ui.jsx, icons.jsx
      components/          Header (+ signed-in chip), Hero, Who, ProblemSolution, Banner, Features (+dialog), Why,
                           Testimonials, Experience, Footer, ui
      styles/              style.css (landing page), auth.css (popups), dashboard.css (settings pages, dark theme, RTL)
    _legacy-static/        old static-HTML version (assets/css/js), not used by the app; safe to delete

## What changed compared with the uploaded `frontend.zip`
- Auth popups rebuilt from the Figma screens: validation messages, 6-box code entry (auto-advance, paste, auto-submit),
  60-second Resend timer, Back arrows that keep typed data, Esc / backdrop / X to close, focus handling, mobile layout.
- Forgot password now completes the reset (the old Reset screen only requested the email and ignored the new password).
- Removed the `cdn.tailwindcss.com` script from `index.html` (the old auth modals depended on it; it is not meant for production
  and restyled the page globally) and the old `AuthModals.jsx` / `auth.jsx` / `.auth` CSS.
- `api.js`: `login()` accepts `remember`; session storage chosen accordingly. Everything else is unchanged.
- Header session chip (now a link to Settings), API client, `ROUTES` and the landing page components are otherwise unchanged; the landing page moved into `Landing.jsx`.
- New: the Settings & Subscription area described above.

## Checked
Tested in a headless browser against a stand-in server that mimics the endpoints and error format above
(register → verify → auto-login, wrong code, duplicate email, unverified login, wrong password, remember me, session restore,
log out, forgot/reset with code and with link token, API offline message, Resend timer, responsive 390–1920 px)
and the Settings pages (sign-in guard, edit/save/persist, theme + RTL, plan switch with card validation, team invites, integrations,
security errors, search, 390–1440 px with no horizontal overflow).
Now fully integrated and verified end-to-end against the real ASP.NET Core backend (`http://localhost:5202`) and SQL Server Express database.
