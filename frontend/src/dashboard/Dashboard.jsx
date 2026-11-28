import { useEffect, useState } from 'react';
import { api } from '../api';
import { asset } from '../assets';
import { Soon } from '../components/ui';
import { navigate } from '../router';
import { Icon } from './icons';
import { SETTINGS, useSettings } from './store';
import { Avatar, Popover } from './ui';
import Profile, { photoSrc } from './settings/Profile';
import Preferences from './settings/Preferences';
import Notifications from './settings/Notifications';
import Billing from './settings/Billing';
import Team from './settings/Team';
import Security from './settings/Security';
import Integrations from './settings/Integrations';
import Workspace from './Workspace';
import { STEPS, projectHref } from './workflow';

// [route id, label, component, search keywords]
export const TABS = [
  ['profile', 'Profile', Profile, 'name email phone photo gender recovery role company'],
  ['preferences', 'Preferences', Preferences, 'language arabic timezone units metric imperial theme dark light date format'],
  ['notifications', 'Notifications', Notifications, 'email alerts weekly summary report analysis quiet hours'],
  ['billing', 'Subscription & Billing', Billing, 'pricing packages plans plan invoice payment card usage upgrade cancel trial subscription'],
  ['team', 'Team Members', Team, 'invite seats roles members colleagues'],
  ['security', 'Security', Security, 'password 2fa two-factor sessions login history devices'],
  ['integrations', 'Integrations', Integrations, 'autodesk arcgis slack drive dropbox api connect'],
];

function Search() {
  const [q, setQ] = useState(''); const [open, setOpen] = useState(false);
  const hits = q.trim() ? TABS.filter((t) => `${t[1]} ${t[3]}`.toLowerCase().includes(q.trim().toLowerCase())) : [];
  const go = (id) => { navigate('#/settings/' + id); setQ(''); setOpen(false); };
  return (
    <div className="d-searchbox">
      <label className="d-search"><Icon n="search" size={20} />
        <input value={q} placeholder="Search…" aria-label="Search settings" onChange={(e) => { setQ(e.target.value); setOpen(true); }} onFocus={() => setOpen(true)} onBlur={() => setTimeout(() => setOpen(false), 120)}
          onKeyDown={(e) => { if (e.key === 'Enter' && hits[0]) go(hits[0][0]); if (e.key === 'Escape') setOpen(false); }} />
      </label>
      {open && q.trim() && <ul className="d-sr">{hits.length ? hits.map((h) => <li key={h[0]}><button type="button" onMouseDown={() => go(h[0])}>{h[1]}</button></li>) : <li className="d-sr__e">No results</li>}</ul>}
    </div>
  );
}

function Topbar({ route }) {
  const S = useSettings(); const feed = S.notificationsFeed || []; const tab = TABS.find((t) => t[0] === route.tab) || TABS[0];
  const logout = () => { navigate('#/'); api.signOut(); };
  return (
    <div className="d-top">
      <nav className="d-crumbs" aria-label="Breadcrumb">
        <a href="#/dashboard" className={route.name === 'dashboard' ? 'cur' : ''}>Dashboard</a>
        {route.name === 'settings' && <><i>/</i><a href="#/settings/profile">Settings &amp; Subscription</a><i>/</i><span>{tab[1]}</span></>}
        {route.name === 'detective' && <><i>/</i><span>Trend Detective</span></>}
      </nav>
      <Search />
      <Popover label="Notifications" trigger={(p) => (
        <button type="button" className="d-bell" aria-label={`Notifications${feed.length ? ` (${feed.length} new)` : ''}`} aria-haspopup="menu" aria-expanded={p['aria-expanded']} onClick={p.toggle}><Icon n="bell" size={22} />{feed.length > 0 && <i />}</button>)}>
        <div className="d-notifs"><h4>Notifications</h4>{feed.length ? feed.map((n) => <div key={n.id}><b>{n.title}</b><p>{n.text}</p></div>) : <p className="d-notifs__e">You're all caught up.</p>}<a href="#/settings/notifications" role="menuitem">Notification settings</a></div>
      </Popover>
      <Popover label="Account menu" trigger={(p) => (
        <button type="button" className="d-user" aria-label="Account menu" aria-haspopup="menu" aria-expanded={p['aria-expanded']} onClick={p.toggle}>
          <Avatar name={S.profile.fullName} photo={photoSrc(S.profile.photo)} size={48} />
          <span><b>{S.profile.fullName || S.profile.email}</b><small>{S.profile.role || 'Member'}</small></span></button>)}>
        <a href="#/settings/profile" role="menuitem">Profile settings</a>
        <a href="#/" role="menuitem">Back to website</a>
        <button type="button" role="menuitem" className="danger" onClick={logout}><Icon n="logout" size={16} /> Log out</button>
      </Popover>
    </div>
  );
}

export default function Dashboard({ route }) {
  const S = useSettings(); const pref = S.preferences;
  const tab = TABS.find((t) => t[0] === route.tab) || TABS[0]; const Page = tab[2];
  useEffect(() => {
    document.title = route.name === 'settings'
      ? `${tab[1]} · Settings | Urbanova`
      : route.name === 'detective'
      ? 'Trend Detective · NASA | Urbanova'
      : 'Dashboard | Urbanova';
  }, [route.name, tab]);
  useEffect(() => { document.querySelector('.d-tabs .on')?.scrollIntoView({ inline: 'center', block: 'nearest' }); }, [route.tab]);
  const notice = SETTINGS.previewNotice && !SETTINGS.remote && !SETTINGS.demo;
  return (
    <div className="dash" data-theme={pref.theme} dir={pref.language === 'ar' ? 'rtl' : 'ltr'} lang={pref.language}>
      <aside className="dash__side" style={{ display: 'flex', flexDirection: 'column' }}>
        <a className="d-brand" href="#/"><span className="d-brand__m"><img src={asset('logo-mark.png')} alt="" /></span>Urbanova</a>
        <nav className="d-nav" aria-label="Main">
          <a href="#/dashboard" className={route.name === 'dashboard' && !route.projectId ? 'on' : ''} aria-current={route.name === 'dashboard' && !route.projectId ? 'page' : undefined}>
            <Icon n="dashboard" size={22} /><span>Dashboard</span>
          </a>
          <a href="#/dashboard" className={route.name === 'dashboard' && route.projectId && route.tab === 'setup' ? 'on' : ''}>
            <Icon n="folder" size={22} /><span>Projects</span>
          </a>
          {route.projectId && <><div className="wf-sidebar-label">PROJECT STEPS</div>{STEPS.map(([id,label]) => <a key={id} href={projectHref(route.projectId,id)} className={route.tab === id ? 'on' : ''} aria-current={route.tab === id ? 'step' : undefined}><span>{label}</span></a>)}</>}
          {!route.projectId && <><a href="#/dashboard">
            <Icon n="file" size={22} /><span>Reports</span>
          </a>
          <a href="#/dashboard">
            <Icon n="layers" size={22} /><span>Files</span>
          </a></>}

          <div style={{ margin: '16px 0 6px 12px', fontSize: '11px', fontWeight: '700', color: 'var(--d-mute)', letterSpacing: '0.05em' }}>
            ANALYSIS PHASE
          </div>
          <a href="#/detective" className={route.name === 'detective' && (!route.sub || route.sub === 'workspace') ? 'on' : ''} aria-current={route.name === 'detective' && (!route.sub || route.sub === 'workspace') ? 'page' : undefined}>
            <Icon n="gauge" size={20} /><span>Trend Detective</span>
          </a>
          <a href="#/detective/hotspots" className={route.name === 'detective' && route.sub === 'hotspots' ? 'on' : ''} aria-current={route.name === 'detective' && route.sub === 'hotspots' ? 'page' : undefined}>
            <Icon n="layers" size={20} /><span>Hotspots &amp; Significance</span>
          </a>

          <div style={{ margin: '16px 0 6px 0', borderTop: '1px solid var(--d-line)' }} />
          <a href="#/settings/profile" className={route.name === 'settings' ? 'on' : ''} aria-current={route.name === 'settings' ? 'page' : undefined}>
            <Icon n="gear" size={22} /><span>Settings</span>
          </a>
        </nav>

        <div style={{ marginTop: 'auto', paddingTop: '32px', fontSize: '11px', color: 'var(--d-mute)', lineHeight: '1.4' }}>
          Project inputs and analysis results are loaded from the scientific workflow service.
        </div>
      </aside>
      <main className="dash__main">
        <Topbar route={route} />
        {route.name === 'settings' && (
          <header className="d-pagehead">
            <h1>SETTINGS & SUBSCRIPTION</h1>
            <p>Manage your account, preferences, and subscription plan.</p>
            {notice && <p className="d-notice" role="note">Preview data: changes on these pages are saved in this browser only until the settings API is connected.</p>}
          </header>
        )}
        <div className="d-shell" style={route.name === 'detective' || (route.name === 'dashboard' && !route.projectId) ? { marginTop: '24px', padding: '32px 36px' } : undefined}>
          {route.name === 'settings' ? (<>
            <nav className="d-tabs" role="tablist" aria-label="Settings sections">
              {TABS.map((t) => <a key={t[0]} href={'#/settings/' + t[0]} role="tab" aria-selected={t[0] === tab[0]} className={t[0] === tab[0] ? 'on' : ''}>{t[1]}</a>)}
            </nav>
            <div className="d-tab" key={tab[0]} role="tabpanel"><Page /></div>
          </>) : route.name === 'detective' ? (
            <Workspace key="detective" route={route} />
          ) : (
            <Workspace key="projects" route={route} />
          )}
        </div>
        <footer className="d-footer">
          <span>Copyright © 2026 Urbanova</span>
          <nav aria-label="Legal"><Soon>Privacy Policy</Soon><Soon>Term and conditions</Soon><Soon>Contact</Soon></nav>
          <span className="d-social">
            {[
              { n: 'linkedin', label: 'LinkedIn', href: 'https://www.linkedin.com/company/urbanova.eg/posts/' },
              { n: 'facebook', label: 'Facebook', href: 'https://www.facebook.com/urbanova.eg' },
              { n: 'twitter', label: 'X', href: 'https://x.com/Urbanova_eg' },
              { n: 'instagram', label: 'Instagram', href: 'https://www.instagram.com/urbanova.eg' },
              { n: 'tiktok', label: 'TikTok', href: 'https://www.tiktok.com/@urbanova.eg' },
            ].map((s) => (
              <a key={s.n} href={s.href} target="_blank" rel="noopener noreferrer" aria-label={s.label}>
                <Icon n={s.n} size={16} />
              </a>
            ))}
          </span>
        </footer>
      </main>
    </div>
  );
}
