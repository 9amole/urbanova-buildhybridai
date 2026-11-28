import { asset } from '../assets';
import { FOOTER_LINKS, SOCIAL_LINKS } from '../data';
import { Cta, Soon } from './ui';

export default function Footer() {
  return (
    <footer className="footer" id="footer">
      <div className="wrap footer__in">
        <div className="footer__brand">
          <a className="logo" href="#top"><img src={asset('logo-mark-footer.png')} alt="" width="36" height="36" /><span>URBANOVA</span></a>
          <p className="slogan">Analyze → Design → Decide</p>
          <Cta route="trial" className="btn btn--navy btn--logo"><img src={asset('logo-mark.png')} alt="" width="32" height="32" />Start Free Trial</Cta>
        </div>
        <div className="links">
          {FOOTER_LINKS.map(([title, items]) => (
            <div key={title}><h3>{title}</h3>{items.map(([label, href]) => <Soon key={label} href={href}>{label}</Soon>)}</div>
          ))}
          <div>
            <h3>Follow us</h3>
            <div className="social">
              {SOCIAL_LINKS.map((s) => (
                <a
                  key={s.key}
                  href={s.href}
                  target="_blank"
                  rel="noopener noreferrer"
                  aria-label={s.label}
                >
                  {s.text}
                </a>
              ))}
            </div>
            <p>Helping engineers and developers turn complex environmental data into confident decisions.</p>
          </div>
        </div>
      </div>
      <div className="wrap footer__bot">
        <span>© 2026 Urbanova. All rights reserved.</span>
        <span><Soon>Cookie Policy</Soon> | <Soon>Privacy Policy</Soon> | <Soon>Terms of Service</Soon></span>
      </div>
    </footer>
  );
}
