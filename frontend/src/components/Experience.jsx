import { useRef, useState } from 'react';
import { EXPERIENCE } from '../data';

export default function Experience() {
  const [on, setOn] = useState(0);
  const refs = useRef([]);
  const onKey = (e, i) => {
    const d = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0; if (!d) return;
    e.preventDefault(); const n = (i + d + EXPERIENCE.length) % EXPERIENCE.length; refs.current[n].focus(); setOn(n);
  };
  return (
    <section className="exp" id="experience">
      <div className="exp__in">
        <h2>Experience Design Beyond The Drawing</h2>
        <p>Turn your engineering designs into data driven environmental decisions. Analyze, simulate, and compare before construction begins</p>
        <div className="exp__cards">
          {EXPERIENCE.map(([t, s], i) => (
            <button key={t} ref={(el) => (refs.current[i] = el)} className={'ecard' + (on === i ? ' is-on' : '')} aria-pressed={on === i} onClick={() => setOn(i)} onKeyDown={(e) => onKey(e, i)}>
              <span><b>{t}</b><small>{s}</small></span><i>✓</i>
            </button>
          ))}
        </div>
      </div>
    </section>
  );
}
