import { useState } from 'react';
import { reduceMotion } from './hooks';
import Header from './components/Header';
import Hero from './components/Hero';
import Who from './components/Who';
import ProblemSolution from './components/ProblemSolution';
import Banner from './components/Banner';
import Features from './components/Features';
import Why from './components/Why';
import Experience from './components/Experience';
import Footer from './components/Footer';
import './styles/hybrid.css';

export default function Landing() {
  const [filter, setFilter] = useState('all');
  const showFeatures = (f) => {
    setFilter(f);
    document.getElementById('features').scrollIntoView({ behavior: reduceMotion() ? 'auto' : 'smooth' });
  };
  return (
    <div id="top">
      <a className="hy-ribbon" href="#/demo/rules">#BuildHybridAI demo: read a permit letter with on-device AI, no account needed →</a>
      <Header />
      <main>
        <Hero />
        <Who onPick={showFeatures} />
        <ProblemSolution />
        <Banner />
        <Features filter={filter} setFilter={setFilter} />
        <Why />
        {/* Testimonials hidden in the competition edition: URBANOVA has no pilot users yet, so no quotes are shown. */}
        <Experience />
      </main>
      <Footer />
    </div>
  );
}
