import { useState } from 'react';
import { reduceMotion } from './hooks';
import Header from './components/Header';
import Hero from './components/Hero';
import Who from './components/Who';
import ProblemSolution from './components/ProblemSolution';
import Banner from './components/Banner';
import Features from './components/Features';
import Why from './components/Why';
import Testimonials from './components/Testimonials';
import Experience from './components/Experience';
import Footer from './components/Footer';

export default function Landing() {
  const [filter, setFilter] = useState('all');
  const showFeatures = (f) => {
    setFilter(f);
    document.getElementById('features').scrollIntoView({ behavior: reduceMotion() ? 'auto' : 'smooth' });
  };
  return (
    <div id="top">
      <Header />
      <main>
        <Hero />
        <Who onPick={showFeatures} />
        <ProblemSolution />
        <Banner />
        <Features filter={filter} setFilter={setFilter} />
        <Why />
        <Testimonials />
        <Experience />
      </main>
      <Footer />
    </div>
  );
}
