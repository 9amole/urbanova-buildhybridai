import { useState } from 'react';
import { asset } from '../assets';
import { PROBLEMS } from '../data';
import { Cta } from './ui';

export default function ProblemSolution() {
  const [sel, setSel] = useState(null);
  return (
    <section className="ps wrap">
      <span className="tag">Problem &amp; Solution</span>
      <div className="head"><h2>Urban Heat &amp; Cost Optimization Shouldn't Be Complicated</h2><p>From analyzing urban heat islands to balancing tight budgets, we help you make confident design decisions at every stage of development.</p></div>
      <div className="ps__grid">
        <ol className="problems">
          {PROBLEMS.map((p, i) => (
            <li key={p} tabIndex={0} className={sel === i ? 'is-on' : undefined} onClick={() => setSel(i)}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setSel(i); } }}>
              <i>{String(i + 1).padStart(2, '0')}</i><span>{p}</span>
            </li>
          ))}
        </ol>
        <div className="solution">
          <div className="solution__img"><img src={asset('solution-map.jpg')} alt="" /><h3>AI Guided Clarity Before You Build</h3></div>
          <div className="solution__foot"><p>Our persistent AI assistant generates budget-aligned scenarios based on real-world thermal parameters, not guessing.</p><Cta route="trial">Start Free Trial</Cta></div>
        </div>
      </div>
    </section>
  );
}
