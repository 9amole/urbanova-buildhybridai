import { useEffect, useRef, useState } from 'react';
import { asset } from '../assets';
import { FEATURES, FILTERS } from '../data';
import { useSlider } from '../hooks';
import { Arrows, Cta } from './ui';

function FeatureDialog({ list, id, onClose, onMove }) {
  const ref = useRef(null);
  const i = list.findIndex((f) => f.id === id), f = list[i];
  useEffect(() => {
    const d = ref.current;
    if (id != null && !d.open) d.showModal();
    if (id == null && d.open) d.close();
  }, [id]);
  const move = (d) => list.length > 1 && onMove(list[(i + d + list.length) % list.length].id);
  return (
    <dialog ref={ref} className="fdlg" id="fdlg" aria-labelledby="fdTitle" onClose={onClose}
      onClick={(e) => { if (e.target === ref.current) ref.current.close(); }}
      onKeyDown={(e) => { if (e.key === 'ArrowRight') move(1); if (e.key === 'ArrowLeft') move(-1); }}>
      {f && (<>
        <button className="fdlg__x" aria-label="Close" onClick={() => ref.current.close()}>×</button>
        <div className="fdlg__img"><img src={asset(f.img)} alt={f.title} /></div>
        <div className="fdlg__b">
          <span className="chip">{f.chip}</span><h3 id="fdTitle">{f.title}</h3><p>{f.text}</p>
          <Cta route="trial">Start Free Trial</Cta>
          <div className="fdlg__nav" aria-label="Browse features">
            <button aria-label="Previous feature" disabled={list.length < 2} onClick={() => move(-1)}>←</button>
            <span aria-live="polite">{i + 1} / {list.length}</span>
            <button aria-label="Next feature" disabled={list.length < 2} onClick={() => move(1)}>→</button>
          </div>
        </div>
      </>)}
    </dialog>
  );
}

export default function Features({ filter, setFilter }) {
  const list = FEATURES.filter((f) => filter === 'all' || f.cat === filter);
  const slider = useSlider([filter]);
  const [sel, setSel] = useState(null);
  const opener = useRef(null);
  useEffect(() => { slider.ref.current.scrollTo({ left: 0 }); }, [filter]); // eslint-disable-line react-hooks/exhaustive-deps
  const open = (e, id) => { opener.current = e.currentTarget; setSel(id); };
  const close = () => { setSel(null); opener.current?.focus({ preventScroll: true }); };
  return (
    <section className="features wrap" id="features">
      <div className="center"><span className="tag">Features</span><h2>Explore Our Core Features</h2><p>From environmental analysis to scenario comparison, discover the tools that help engineers make better decisions.</p></div>
      <div className="filters" role="tablist" aria-label="Feature categories">
        {FILTERS.map(([key, label]) => (
          <button key={key} role="tab" data-filter={key} aria-selected={filter === key} className={filter === key ? 'is-active' : undefined} onClick={() => setFilter(key)}>{label}</button>
        ))}
      </div>
      <Arrows slider={slider} className="arrows arrows--c" />
      <div className="track track--feat" id="featTrack" ref={slider.ref} onKeyDown={slider.onKeyDown}>
        {list.map((f) => (
          <div key={f.id} className="fcard" data-cat={f.cat} tabIndex={0} role="button" aria-haspopup="dialog"
            onClick={(e) => open(e, f.id)} onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open(e, f.id); } }}>
            <img src={asset(f.img)} alt="" />
            <div><section><h3>{f.title}</h3><p>{f.text}</p></section><span className="chip">{f.chip}</span></div>
          </div>
        ))}
      </div>
      <FeatureDialog list={list} id={sel} onClose={close} onMove={setSel} />
    </section>
  );
}
