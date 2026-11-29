import { useCallback, useEffect, useState } from 'react';
import { api } from '../api';
import { navigate } from '../router';
import ProjectCatalog from './ProjectCatalog';
import SiteSetup from './SiteSetup';
import { Inputs, Rules, Readiness, Scenarios, RunAnalysis } from './ProjectSteps';
import Results from './WorkflowResults';
import ProjectSummary from './ProjectSummary';
import Compare from './WorkflowCompare';
import Reports from './WorkflowReports';
import ProjectTrends, { GlobalTrends } from './ProjectTrends';
import { STEPS, science, projectHref } from './workflow';
import '../styles/workflow.css';
import EngineWorkspace from '../engine/EngineWorkspace';

export default function Workspace({ route }) {
  if (route.name === 'detective') return <ProjectCatalog />; // Trend Detective is not part of engine df668dd
  if (!route.projectId) return <ProjectCatalog />;
  // Checked here, not inside ProjectWorkspace, so its hooks always run in the same order.
  if (route.tab?.startsWith('engine-')) return <EngineProject key={`engine-${route.projectId}`} route={route} />;
  return <ProjectWorkspace key={route.projectId} route={route} />;
}
// The same engine (df668dd) through its contract 2.0 service, opened from the "Engine (contract 2.0)" step.
// The full project workflow (ProjectWorkspace, below) uses the engine's workflow API through the backend bridge.
function EngineProject({ route }) {
  const [project, setProject] = useState(null);
  useEffect(() => { let alive = true; api.projects.get(route.projectId).then(p => alive && setProject(p)).catch(() => {}); return () => { alive = false; }; }, [route.projectId]);
  return <>
    <p className="wf-message"><a href={projectHref(route.projectId, 'setup')}>← Back to the project workflow</a> · The same engine through its contract 2.0 service (the backend's production integration).</p>
    <EngineWorkspace projectId={route.projectId} projectName={project?.name} tab={route.tab.replace(/^engine-/, '')} hrefFor={tab => projectHref(route.projectId, `engine-${tab}`)} />
  </>;
}
export function ProjectWorkspace({ route }) {
  const [project,setProject] = useState(null), [remote,setRemote] = useState(null), [meta,setMeta] = useState(null);
  const [error,setError] = useState(''), [remoteError,setRemoteError] = useState(''), [notice,setNotice] = useState('');
  const [busy,setBusy] = useState(false), [version,setVersion] = useState(0), [selectedRun,setSelectedRun] = useState(route.runId || '');
  useEffect(()=>{if(route.runId)setSelectedRun(route.runId);},[route.runId]);
  const step = route.tab==='dashboard'?'summary':route.tab || 'setup';
  const reload = useCallback(async () => {
    const saved = await api.projects.get(route.projectId); setProject(saved); setRemoteError('');
    if (saved.scientificProjectId) {
      try { setRemote(await science(`/projects/${saved.scientificProjectId}`)); }
      catch(e) {setRemote(null);setRemoteError(e.message);}
    } else setRemote(null);
    setVersion(v => v+1);
  },[route.projectId]);
  useEffect(() => { let alive=true;
    api.projects.get(route.projectId).then(p=>{if(alive)setProject(p);}).catch(e=>alive && setError(e.message));
    science('/meta').then(m=>alive && setMeta(m)).catch(e=>alive && setRemoteError(e.message));
    return()=>{alive=false;};
  },[route.projectId]);
  useEffect(()=>{if(!project?.scientificProjectId)return;let alive=true;
    science(`/projects/${project.scientificProjectId}`).then(r=>alive && setRemote(r)).catch(e=>alive && setRemoteError(e.message));
    return()=>{alive=false;};
  },[project?.scientificProjectId]);
  const act = async (fn,message) => {
    setBusy(true);setError('');setNotice('');
    try {const result=await fn();if(message)setNotice(message+(result?.warnings?.length?` Review: ${result.warnings.join(' ')}`:''));return result;}
    catch(e){setError(e.message || 'The operation could not be completed.');return undefined;}
    finally{setBusy(false);}
  };
  const refresh=async()=>{setVersion(v=>v+1);};
  if(!project)return <div className="wf">{error?<p className="wf-message error">{error}</p>:<p role="status">Loading your saved project…</p>}<a href="#/dashboard">Back to dashboard</a></div>;
  const index=STEPS.findIndex(([id])=>id===step), title=step==='setup'?'Project Setup':step==='summary'?'Project Dashboard':STEPS[index]?.[1].replace(/^\d+ · /,'') || 'Site';
  const shared={pid:project.scientificProjectId,project,remote,meta,act,busy,version,refresh};
  const openResults=id=>{setSelectedRun(id);navigate(projectHref(project.id,'results',id));};
  return <div className="wf">
    <header className="wf-page-head"><div><a className="wf-back" href="#/dashboard">Projects / {project.name}</a><h1>{title}</h1><p>{step==='setup'?'Define the site, add its boundary, then connect the analysis service.':`${project.name} · Saved project workflow`}</p></div>
      <div className="wf-actions">{index>0 && <a className="wf-button" href={projectHref(project.id,STEPS[index-1][0])}>← {STEPS[index-1][1]}</a>}{index>=0 && index<STEPS.length-1 && <a className="wf-button" href={projectHref(project.id,STEPS[index+1][0])}>{STEPS[index+1][1]} →</a>}</div></header>
    {project.syntheticData && <p className="wf-message">SYNTHETIC / TEST DATA · This label applies to project outputs and reports.</p>}
    <nav className="wf-step-nav" aria-label="Project steps"><a className={step==='setup'?'active':''} href={projectHref(project.id,'setup')}>Setup</a>{STEPS.map(([id,label])=><a key={id} className={step===id?'active':''} href={projectHref(project.id,id)}>{label}</a>)}</nav>
    {error && <p className="wf-message error" role="alert">{error}</p>}{notice && <p className="wf-message ok" role="status">{notice}</p>}
    {remoteError && <p className="wf-message error">Analysis service: {remoteError} <button onClick={()=>act(reload)}>Retry connection</button></p>}
    {busy && <p className="wf-busy" role="status">Saving / processing your request…</p>}
    {['setup','overview'].includes(step) ? <SiteSetup key={project.rowVersion} project={project} remote={remote} meta={meta} act={act} reload={reload} busy={busy} setup={step==='setup'} />
      : !project.scientificProjectId || !remote || !meta ? <section className="wf-panel"><h2>Complete the site setup first</h2><p>The project is saved in the backend database. Save its coordinates and connect the site before using scientific inputs and results.</p><a className="wf-button" href={projectHref(project.id)}>Open Project Setup</a></section>
      : step==='inputs'?<Inputs {...shared}/>:step==='rules'?<Rules {...shared}/>:step==='readiness'?<Readiness {...shared}/>:step==='scenarios'?<Scenarios {...shared}/>
      :step==='analysis'?<RunAnalysis key="design-analysis" {...shared} onResults={openResults}/>:step==='trends'?<ProjectTrends key="site-trends" {...shared} initialRun={route.runId}/>
      :step==='results'?<Results {...shared} initialRun={route.runId || selectedRun} onRun={openResults}/>:step==='compare'?<Compare {...shared}/>:step==='report'?<Reports {...shared} initialRun={route.runId}/>:<ProjectSummary {...shared}/>}
  </div>;
}
