(() => {
  const $ = (s, r = document) => r.querySelector(s), $$ = (s, r = document) => [...r.querySelectorAll(s)];
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const burger = $('.burger'), header = $('.header');
  burger.addEventListener('click', () => burger.setAttribute('aria-expanded', header.classList.toggle('open')));
  $$('.menu a').forEach(a => a.addEventListener('click', () => { header.classList.remove('open'); burger.setAttribute('aria-expanded', 'false'); }));

  // Nav highlight: the active item is the one whose section is closest above the reading line.
  // Page order and nav order differ, so every link lists its own sections (data-spy).
  const links = $$('.nav a'), groups = links.map(a => (a.dataset.spy || a.getAttribute('href').slice(1)).split(' ').map(id => id === 'top' ? $('.hero') : document.getElementById(id)));
  const spy = () => {
    const atEnd = innerHeight + scrollY >= document.documentElement.scrollHeight - 4;
    let best = 0, bestTop = -Infinity;
    groups.forEach((g, n) => g.forEach(s => { const t = s.getBoundingClientRect().top; if (t <= innerHeight * .4 && t > bestTop) { bestTop = t; best = n; } }));
    if (atEnd) best = links.length - 1;
    links.forEach((a, n) => { a.classList.toggle('is-active', n === best); n === best ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current'); });
  };
  addEventListener('scroll', spy, { passive: true }); addEventListener('resize', spy); spy();

  // Sliders: arrows disable at the ends, mouse drag, keyboard arrows, wheel (shift) scrolling
  const step = t => (t.querySelector(':scope > :not([hidden])')?.offsetWidth || 300) + parseFloat(getComputedStyle(t).columnGap || 24);
  const sync = t => { const box = $(`.arrows[data-target="#${t.id}"]`); if (!box) return; const [p, n] = $$('button', box);
    p.disabled = t.scrollLeft <= 2; n.disabled = t.scrollLeft + t.clientWidth >= t.scrollWidth - 2; };
  $$('.track').forEach(t => {
    const box = $(`.arrows[data-target="#${t.id}"]`);
    if (box) { const [p, n] = $$('button', box);
      p.onclick = () => t.scrollBy({ left: -step(t), behavior: 'smooth' });
      n.onclick = () => t.scrollBy({ left: step(t), behavior: 'smooth' }); }
    t.addEventListener('scroll', () => sync(t), { passive: true }); addEventListener('resize', () => sync(t)); sync(t);
    t.addEventListener('keydown', e => { if (e.target !== t && !e.target.matches('.pcard,.fcard')) return;
      if (e.key === 'ArrowRight') { e.preventDefault(); t.scrollBy({ left: step(t), behavior: 'smooth' }); }
      if (e.key === 'ArrowLeft') { e.preventDefault(); t.scrollBy({ left: -step(t), behavior: 'smooth' }); } });
    let down = false, sx = 0, sl = 0, moved = false;
    t.addEventListener('pointerdown', e => { if (e.pointerType !== 'mouse' || e.button) return; down = true; moved = false; sx = e.clientX; sl = t.scrollLeft; });
    addEventListener('pointermove', e => { if (!down) return; const dx = e.clientX - sx;
      if (!moved && Math.abs(dx) > 6) { moved = true; t.classList.add('is-drag'); }
      if (moved) t.scrollLeft = sl - dx; });
    addEventListener('pointerup', () => { if (!down) return; down = false; t.classList.remove('is-drag'); });
    t.addEventListener('click', e => { if (moved) { e.stopPropagation(); e.preventDefault(); moved = false; } }, true);
  });

  // Feature filters (also used by the "Who is this for" cards)
  const setFilter = f => {
    $$('.filters button').forEach(x => { const on = x.dataset.filter === f; x.classList.toggle('is-active', on); x.setAttribute('aria-selected', on); });
    $$('.fcard').forEach(c => c.hidden = f !== 'all' && c.dataset.cat !== f);
    const t = $('#featTrack'); t.scrollTo({ left: 0 }); sync(t);
  };
  $$('.filters button').forEach(b => b.addEventListener('click', () => setFilter(b.dataset.filter)));

  // "Who is this for" cards: jump to the matching features
  const goFeatures = c => { setFilter(c.dataset.filter); $('#features').scrollIntoView({ behavior: reduce ? 'auto' : 'smooth' }); };
  $$('.pcard').forEach(c => {
    c.addEventListener('click', e => { e.preventDefault(); goFeatures(c); });
    c.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); goFeatures(c); } });
  });

  // Feature detail dialog with previous / next browsing across the visible cards
  const dlg = $('#fdlg'), cur = { el: null };
  const visible = () => $$('.fcard').filter(c => !c.hidden);
  const fill = c => {
    cur.el = c; const list = visible(), i = list.indexOf(c);
    $('#fdImg').src = $('img', c).src; $('#fdImg').alt = $('h3', c).textContent;
    $('#fdTitle').textContent = $('h3', c).textContent; $('#fdText').textContent = $('p', c).textContent; $('#fdChip').textContent = $('.chip', c).textContent;
    $('#fdCount').textContent = `${i + 1} / ${list.length}`;
    $('#fdPrev').disabled = $('#fdNext').disabled = list.length < 2;
  };
  const move = d => { const l = visible(); if (l.length > 1) fill(l[(l.indexOf(cur.el) + d + l.length) % l.length]); };
  $$('.fcard').forEach(c => {
    const open = () => { fill(c); dlg.showModal(); };
    c.addEventListener('click', open);
    c.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open(); } });
  });
  $('#fdPrev').onclick = () => move(-1); $('#fdNext').onclick = () => move(1);
  dlg.addEventListener('keydown', e => { if (e.key === 'ArrowRight') move(1); if (e.key === 'ArrowLeft') move(-1); });
  $('.fdlg__x').onclick = () => dlg.close();
  dlg.addEventListener('click', e => { if (e.target === dlg) dlg.close(); });
  dlg.addEventListener('close', () => cur.el?.focus({ preventScroll: true }));

  // Problem list: select one item
  const probs = $$('.problems li');
  const pick = li => probs.forEach(x => x.classList.toggle('is-on', x === li));
  probs.forEach(li => { li.addEventListener('click', () => pick(li)); li.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(li); } }); });

  // Testimonials (add more objects here to enable cycling)
  const quotes = [{ name: 'Ahmed Hassan', role: 'Senior Site Engineer', text: $('#qText').textContent, note: $('#qNote').textContent }];
  let q = 0;
  const show = () => { const d = quotes[q]; $('#qName').textContent = d.name; $('#qRole').textContent = d.role; $('#qText').textContent = d.text; $('#qNote').textContent = d.note; };
  const [qp, qn] = $$('[data-quote] button');
  qp.onclick = () => { q = (q - 1 + quotes.length) % quotes.length; show(); };
  qn.onclick = () => { q = (q + 1) % quotes.length; show(); };

  // Experience cards: toggle + left/right arrow keys
  const ecs = $$('.ecard');
  const sel = c => ecs.forEach(x => { x.classList.toggle('is-on', x === c); x.setAttribute('aria-pressed', x === c); });
  ecs.forEach((c, i) => {
    c.addEventListener('click', () => sel(c));
    c.addEventListener('keydown', e => { const d = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0; if (!d) return; e.preventDefault(); const n = ecs[(i + d + ecs.length) % ecs.length]; n.focus(); sel(n); });
  });

  // Count-up for the headline numbers, once, when they scroll into view
  if (!reduce && 'IntersectionObserver' in window) {
    const io = new IntersectionObserver(es => es.forEach(en => {
      if (!en.isIntersecting) return; io.unobserve(en.target);
      const el = en.target, end = +el.dataset.count, t0 = performance.now(), fmt = n => end >= 1000 ? n.toLocaleString('en-US') : n;
      const tick = t => { const k = Math.min((t - t0) / 1100, 1), e = 1 - Math.pow(1 - k, 3); el.textContent = fmt(Math.round(end * e)); if (k < 1) requestAnimationFrame(tick); };
      requestAnimationFrame(tick);
    }), { threshold: .6 });
    $$('[data-count]').forEach(el => { el.textContent = '0'; io.observe(el); });
  }

  // Button destinations → the real backend flows (see js/auth.js):
  // 'create-account' / 'trial' open the register dialog, 'login' opens the login dialog.
  $$('[data-route]').forEach(a => a.addEventListener('click', e => {
    e.preventDefault();
    window.UrbanovaAuth?.open(a.dataset.route, a);
  }));
  $$('a[href="#"]:not([data-route])').forEach(a => a.addEventListener('click', e => e.preventDefault()));
})();
