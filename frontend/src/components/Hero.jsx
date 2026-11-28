import { asset } from '../assets';
import { Count } from '../hooks';
import { Cta } from './ui';

export default function Hero() {
  return (
    <section className="hero wrap" id="hero">
      <div className="hero__grid">
        <div className="hero__text">
          <h1>Where Architectural Precision Meets Sustainable Innovation</h1>
          <p>Analyze site climate and CAD drafts, simulate interactive 2D &amp; 3D models, and unlock budget smart AI suggestions for sustainable urban developments</p>
          <Cta route="trial" className="btn btn--navy btn--logo"><img src={asset('logo-mark.png')} alt="" width="32" height="32" />Start Free Trial</Cta>
        </div>
        <img className="hero__map" src={asset('hero-map.jpg')} alt="Urban masterplan environmental impact map showing a low impact zone and a high flood risk zone" />
      </div>
      <div className="stats">
        <div className="card stat stat--rating">
          <div className="rate"><img src={asset('avatars.png')} alt="" width="136" height="40" /><div><b>★ 4.8</b><small>Average rating</small></div></div>
          <p>Trusted by +2000 Arch Developer</p>
        </div>
        <div className="stats__pair">
          <div className="card stat"><b><Count end={3} />x</b><p>Faster Design Decisions</p></div>
          <div className="card stat stat--dark"><b>&lt; 7 min</b><p>Analysis Speed</p></div>
        </div>
      </div>
    </section>
  );
}
