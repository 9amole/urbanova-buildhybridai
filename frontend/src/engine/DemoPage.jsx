// Public online demo for judges: no account, no backend. The hybrid AI runs in the visitor's browser.
import EngineWorkspace from './EngineWorkspace';

export default function DemoPage({ tab }) {
  return <main className="hy-demo">
    <div className="hy-demo__bar"><a href="#/"><b>URBANOVA</b></a><span>Hybrid AI for urban-heat and permit checks · #BuildHybridAI demo</span></div>
    <EngineWorkspace demo tab={tab} hrefFor={t => `#/demo/${t}`} />
  </main>;
}
