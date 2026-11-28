import { asset } from '../assets';
import { WHO } from '../data';
import { useSlider } from '../hooks';
import { Arrows } from './ui';

/** Each card sends the visitor to the Features section with a matching filter. */
export default function Who({ onPick }) {
  const slider = useSlider();
  const pick = (e, f) => { e.preventDefault(); onPick(f); };
  return (
    <section className="who wrap">
      <div className="who__intro">
        <span className="tag">who is this for</span>
        <h2>Built for Every Stage of Design.</h2>
        <p>Whether you're analyzing a single site, comparing design scenarios, or managing multiple projects — discover how Urbanova fits your workflow</p>
        <Arrows slider={slider} />
      </div>
      <div className="track" id="whoTrack" ref={slider.ref} onKeyDown={slider.onKeyDown}>
        {WHO.map((w) => (
          <article key={w.name} className="pcard" data-filter={w.filter} tabIndex={0} aria-label={`${w.name}: see related features`}
            onClick={(e) => pick(e, w.filter)} onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') pick(e, w.filter); }}>
            <span className="ph"><img src={asset(w.img)} alt="" /></span>
            <div><h3>{w.name}</h3><a className="go" href="#features" aria-label={w.name}>↗</a></div>
          </article>
        ))}
      </div>
    </section>
  );
}
