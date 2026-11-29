// Public online demo for judges: no account, no backend. The team's full project workflow (Setup to Dashboard)
// on a recorded run of case study NC-01; the hybrid AI (permit reader, explainer) runs live in the visitor's browser.
import { ProjectWorkspace } from '../dashboard/Workspace';
import { DEMO_PROJECT_ID } from '../demoWorkflow';
import EngineWorkspace from './EngineWorkspace';
import '../styles/dashboard.css';
import '../styles/hybrid.css';

export default function DemoPage({ route }) {
  const tab = route.tab || 'summary';
  return <main className="hy-demo">
    <div className="hy-demo__bar"><a href="#/"><b>URBANOVA</b></a><span>Hybrid AI for urban-heat and permit checks · #BuildHybridAI online demo</span></div>
    <p className="wf-message">ONLINE DEMO · Case study NC-01: a real vacant plot in New Cairo with a fictitious design, permit letter and prices.
      Every screen shows a real run of the URBANOVA engine (live satellite and climate data), recorded through the backend. You can read
      the permit on <a href={`#/demo/rules`}>Planning rules</a> and explain the result on <a href={`#/demo/results`}>Results</a> with the hybrid AI,
      which runs here in your browser. Steps that run the engine need the full stack (see RUN_LOCALLY.md).</p>
    {tab.startsWith('engine-')
      ? <EngineWorkspace demo tab={tab.replace(/^engine-/, '')} hrefFor={t => `#/demo/engine-${t}`} />
      : <ProjectWorkspace key="demo" route={{ name: 'dashboard', projectId: DEMO_PROJECT_ID, tab, runId: route.runId }} />}
  </main>;
}
