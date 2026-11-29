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
          <div className="rate"><div><b>On device</b><small>Gemini Nano via Firebase AI Logic</small></div></div>
          <p>Confidential permit letters are read in the browser and never uploaded</p>
        </div>
        <div className="stats__pair">
          <div className="card stat"><b><Count end={82} /></b><p>CAD shapes read in case study NC-01</p></div>
          <div className="card stat stat--dark"><b>~3 min</b><p>Full analysis, live satellite and climate data (NC-01)</p></div>
        </div>
      </div>
    </section>
  );
}
