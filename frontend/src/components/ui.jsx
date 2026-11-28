import { ROUTES } from '../config';
import { openAuth } from '../auth';

/** Entry points handled by the auth dialog instead of navigation (see src/auth.jsx). */
const AUTH_ROUTES = new Set(['trial', 'create-account', 'login']);

/**
 * Button/link that opens the auth dialog for the account routes (Create account,
 * Log in, Start Free Trial) or goes to ROUTES[route] for any other route.
 * Stays in place while the route is still '#'.
 */
export function Cta({ route, className = 'btn btn--navy', children }) {
  const to = ROUTES[route] ?? '#';
  return (
    <a className={className} href={to} data-route={route}
      onClick={(e) => {
        if (AUTH_ROUTES.has(route)) { e.preventDefault(); openAuth(route); }
        else if (to === '#') e.preventDefault();
      }}>{children}</a>
  );
}

/** Placeholder link: does nothing (no jump to the top) until a real href is given. */
export function Soon({ href = '#', children, ...rest }) {
  return <a href={href} {...rest} onClick={href === '#' ? (e) => e.preventDefault() : undefined}>{children}</a>;
}

export function Arrows({ slider, className = 'arrows' }) {
  return (
    <div className={className}>
      <button aria-label="Previous" disabled={slider.start} onClick={slider.prev}>←</button>
      <button aria-label="Next" disabled={slider.end} onClick={slider.next}>→</button>
    </div>
  );
}
