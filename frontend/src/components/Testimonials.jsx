import { useState } from 'react';
import { asset } from '../assets';
import { FACES, QUOTES } from '../data';
import { Count } from '../hooks';

export default function Testimonials() {
  const [q, setQ] = useState(0);
  const d = QUOTES[q];
  const go = (n) => setQ((q + n + QUOTES.length) % QUOTES.length);
  return (
    <section className="testi wrap" id="testimonials">
      <span className="tag">Testimonials</span>
      <div className="head"><h2>Trusted by Engineers. Built for Every Project.</h2><p>From consulting offices to real estate developers, discover why engineering teams choose Urbanova for every project.</p></div>
      <div className="testi__grid">
        <div className="testi__left">
          <div className="faces">{FACES.map((f) => <img key={f} src={asset(f)} alt="" />)}</div>
          <div className="card big"><b><Count end={5000} />+</b><span>Engineers Trust Urbanova</span><p>Consulting offices, engineering firms, and real estate developers choose Urbanova for data-driven environmental decisions.</p></div>
        </div>
        <article className="quote">
          <div className="quote__img">
            <img src={asset(d.img)} alt={d.name} />
            <div className="arrows"><button aria-label="Previous testimonial" onClick={() => go(-1)}>←</button><button aria-label="Next testimonial" onClick={() => go(1)}>→</button></div>
          </div>
          <div className="quote__body"><h3>{d.name}</h3><small>{d.role}</small><blockquote>{d.text}</blockquote><p>{d.note}</p></div>
        </article>
      </div>
    </section>
  );
}
