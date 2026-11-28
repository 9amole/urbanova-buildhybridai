import { useCallback, useEffect, useRef, useState } from 'react';

export const reduceMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

/** Horizontal slider: edge detection for the arrows, mouse drag, keyboard arrows. */
export function useSlider(deps = []) {
  const ref = useRef(null);
  const [edge, setEdge] = useState({ start: true, end: false });
  const sync = useCallback(() => {
    const t = ref.current; if (!t) return;
    setEdge({ start: t.scrollLeft <= 2, end: t.scrollLeft + t.clientWidth >= t.scrollWidth - 2 });
  }, []);
  const by = (d) => {
    const t = ref.current, gap = parseFloat(getComputedStyle(t).columnGap || 24);
    t.scrollBy({ left: d * ((t.firstElementChild?.offsetWidth || 300) + gap), behavior: 'smooth' });
  };

  useEffect(() => {
    const t = ref.current; let down = false, sx = 0, sl = 0, moved = false;
    const pd = (e) => { if (e.pointerType !== 'mouse' || e.button) return; down = true; moved = false; sx = e.clientX; sl = t.scrollLeft; };
    const pm = (e) => {
      if (!down) return; const dx = e.clientX - sx;
      if (!moved && Math.abs(dx) > 6) { moved = true; t.classList.add('is-drag'); }
      if (moved) t.scrollLeft = sl - dx;
    };
    const pu = () => { if (!down) return; down = false; t.classList.remove('is-drag'); };
    const ck = (e) => { if (moved) { e.stopPropagation(); e.preventDefault(); moved = false; } }; // a drag is not a click
    t.addEventListener('pointerdown', pd); addEventListener('pointermove', pm); addEventListener('pointerup', pu);
    t.addEventListener('click', ck, true); t.addEventListener('scroll', sync, { passive: true }); addEventListener('resize', sync);
    sync();
    return () => {
      t.removeEventListener('pointerdown', pd); removeEventListener('pointermove', pm); removeEventListener('pointerup', pu);
      t.removeEventListener('click', ck, true); t.removeEventListener('scroll', sync); removeEventListener('resize', sync);
    };
  }, [sync]);

  useEffect(sync, deps); // eslint-disable-line react-hooks/exhaustive-deps

  const onKeyDown = (e) => {
    if (e.target !== ref.current && !e.target.matches('.pcard,.fcard')) return;
    if (e.key === 'ArrowRight') { e.preventDefault(); by(1); }
    if (e.key === 'ArrowLeft') { e.preventDefault(); by(-1); }
  };
  return { ref, start: edge.start, end: edge.end, prev: () => by(-1), next: () => by(1), onKeyDown };
}

/** Index of the nav item whose section is closest above the reading line (groups = section ids per item). */
export function useScrollSpy(groups) {
  const [active, setActive] = useState(0);
  useEffect(() => {
    const run = () => {
      const atEnd = innerHeight + scrollY >= document.documentElement.scrollHeight - 4;
      let best = 0, bestTop = -Infinity;
      groups.forEach((g, n) => g.forEach((id) => {
        const el = document.getElementById(id); if (!el) return;
        const t = el.getBoundingClientRect().top;
        if (t <= innerHeight * 0.4 && t > bestTop) { bestTop = t; best = n; }
      }));
      setActive(atEnd ? groups.length - 1 : best);
    };
    run(); addEventListener('scroll', run, { passive: true }); addEventListener('resize', run);
    return () => { removeEventListener('scroll', run); removeEventListener('resize', run); };
  }, []); // eslint-disable-line react-hooks/exhaustive-deps
  return active;
}

/** Number that counts up once, when it scrolls into view. */
export function Count({ end }) {
  const ref = useRef(null); const [v, setV] = useState(end);
  useEffect(() => {
    if (reduceMotion() || !('IntersectionObserver' in window)) return;
    setV(0); let raf;
    const io = new IntersectionObserver(([en]) => {
      if (!en.isIntersecting) return; io.disconnect(); const t0 = performance.now();
      const tick = (t) => { const k = Math.min((t - t0) / 1100, 1); setV(Math.round(end * (1 - Math.pow(1 - k, 3)))); if (k < 1) raf = requestAnimationFrame(tick); };
      raf = requestAnimationFrame(tick);
    }, { threshold: 0.6 });
    io.observe(ref.current);
    return () => { io.disconnect(); cancelAnimationFrame(raf); };
  }, [end]);
  return <span ref={ref}>{end >= 1000 ? v.toLocaleString('en-US') : v}</span>;
}
