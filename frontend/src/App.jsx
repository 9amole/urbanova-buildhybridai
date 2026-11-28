import { useEffect } from 'react';
import { AuthLayer, openAuth, useAuthSession } from './auth';
import AcceptInvite from './auth/AcceptInvite';
import { parseRoute, useHash } from './router';
import Landing from './Landing';
import Dashboard from './dashboard/Dashboard';
import DemoPage from './engine/DemoPage';

export default function App() {
  const route = parseRoute(useHash());
  const session = useAuthSession();
  // The dashboard needs a signed-in user: otherwise show the landing page and ask to log in (the route is kept, so it opens after login).
  // The invitation page and detective handle their own sign-in prompt / public view.
  useEffect(() => {
    if (route.name !== 'landing' && route.name !== 'accept-invite' && route.name !== 'detective' && route.name !== 'demo' && !session) openAuth('login');
  }, [route.name, session]);
  useEffect(() => { window.scrollTo(0, 0); }, [route.name, route.tab]);

  return (
    <>
      {route.name === 'demo' ? <DemoPage tab={route.tab} /> : route.name === 'accept-invite'
        ? <AcceptInvite token={route.token} />
        : (route.name !== 'landing' ? <Dashboard route={route} /> : <Landing />)}
      <AuthLayer />
    </>
  );
}
