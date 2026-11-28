import { useState } from 'react';
import { asset } from '../assets';
import { NAV } from '../data';
import { useScrollSpy } from '../hooks';
import { api } from '../api';
import { useAuthSession } from '../auth';
import { Cta } from './ui';

export default function Header() {
  const [open, setOpen] = useState(false);
  const active = useScrollSpy(NAV.map((n) => n.spy));
  const session = useAuthSession();
  return (
    <header className={'header' + (open ? ' open' : '')}>
      <div className="wrap header__in">
        <a className="logo" href="#top"><img src={asset('logo-mark.png')} alt="" width="45" height="45" /><span>URBANOVA</span></a>
        <button className="burger" aria-label="Menu" aria-expanded={open} aria-controls="menu" onClick={() => setOpen(!open)}><i /><i /><i /></button>
        <div className="menu" id="menu">
          <nav className="nav" aria-label="Main">
            {NAV.map((n, i) => (
              <a key={n.href} href={n.href} className={i === active ? 'is-active' : undefined} aria-current={i === active ? 'true' : undefined} onClick={() => setOpen(false)}>{n.label}</a>
            ))}
          </nav>
          <div className="header__btns">
            {session ? (
              <span className="header__me">
                <a className="btn btn--line" href="#/dashboard">Workspace</a>
                <a className="btn btn--line btn--name" href="#/settings/profile" title={session.email ? `Signed in as ${session.email} · open Settings` : 'Open Settings'}>
                  {session.displayName || session.email || 'Signed in'}
                </a>
                <button className="btn btn--navy" type="button" onClick={() => api.signOut()}>Log out</button>
              </span>
            ) : (
              <><Cta route="create-account">Create account</Cta><Cta route="login" className="btn btn--line">Log in</Cta></>
            )}
          </div>
        </div>
      </div>
    </header>
  );
}
