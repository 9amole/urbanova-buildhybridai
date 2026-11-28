import { asset } from '../assets';
import { Count } from '../hooks';
import { Cta } from './ui';

export default function Why() {
  return (
    <section className="why wrap" id="why">
      <span className="tag">Why Urbanova</span>
      <div className="head"><h2>More Than an Environmental Simulator</h2><p>From CAD upload to automated cost-thermal balancing, URBANOVA transforms complex environmental data into actionable, budget-aware design choices.</p></div>
      <div className="bento">
        <div className="bcard b1"><div><h3>Persistent AI Assistance</h3><p>Context aware built in prompts guide you step by step through urban heat diagnostics and mitigation choices no prompt engineering required</p></div><Cta route="create-account">Create account</Cta><img src={asset('why-1.jpg')} alt="" /></div>
        <div className="bcard b2"><h3>Data Integration</h3><div className="row"><p>Real time thermal &amp; cost trade off calculation</p><b>2 in 1</b></div></div>
        <div className="bcard b3"><h3>Target Budget Engine</h3><p>Simulate design changes within strict financial limits without risking budget overruns.</p><b>-<Count end={15} />% Buffer</b></div>
        <div className="bcard b4"><div><h3>Dual User</h3><h4>Ecosystem for Teams &amp; Clients</h4><p>Seamlessly switch between detailed engineering workflows for consultants and clean, interactive presentations for investors.</p></div><img src={asset('why-2.jpg')} alt="" /></div>
      </div>
    </section>
  );
}
