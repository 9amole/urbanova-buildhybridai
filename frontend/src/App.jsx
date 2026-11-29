import { useEffect } from 'react';
import { AuthLayer, openAuth, useAuthSession } from './auth';
import AcceptInvite from './auth/AcceptInvite';
import { parseRoute, useHash } from './router';
import Landing from './Landing';
import Dashboard from './dashboard/Dashboard';
import DemoPage from './engine/DemoPage';
import { enableDemo } from './demoWorkflow';

export default function App() {
  const route = parseRoute(useHash());
  // Demo mode is decided by the route on every render, so leaving #/demo always returns to the real backend.
  enableDemo(route.name === 'demo');
  const session = useAuthSession();
  // The dashboard needs a signed-in user: otherwise show the landing page and ask to log in (the route is kept, so it opens after login).
  // The invitation page and detective handle their own sign-in prompt / public view.
  useEffect(() => {
    if (route.name !== 'landing' && route.name !== 'accept-invite' && route.name !== 'detective' && route.name !== 'demo' && !session) openAuth('login');
  }, [route.name, session]);
  useEffect(() => { window.scrollTo(0, 0); }, [route.name, route.tab]);

  return (
    <>
      {route.name === 'demo' ? <DemoPage route={route} /> : route.name === 'accept-invite'
        ? <AcceptInvite token={route.token} />
        // Signed out on a dashboard/settings route: show the landing page under the sign-in dialog (the Dashboard
        // needs the user's settings and crashed to a blank page without a session). The route is kept for after login.
        : (route.name !== 'landing' && (session || route.name === 'detective') ? <Dashboard route={route} /> : <Landing />)}
      <AuthLayer />
    </>
  );
}
