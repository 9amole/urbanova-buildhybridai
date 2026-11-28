import { useEffect, useRef, useState } from 'react';
import { api } from '../api';
import { navigate } from '../router';

// Reuse the scientific workflow; the dashboard owns authentication and transport.
export default function Workspace({ route }) {
  const frame = useRef(null);
  const [loaded, setLoaded] = useState(false);
  const base = `${api.baseUrl || location.origin}/api/workflow-ui/index.html`;
  const origin = new URL(base).origin;
  const [initialHash] = useState(() => route.name === 'detective' ? '#/detective' : route.projectId
    ? `#/p/${encodeURIComponent(route.projectId)}/${route.tab === 'setup' ? 'overview' : route.tab || 'overview'}`
    : '#/projects');
  const src = `${base}?embedded=1&parentOrigin=${encodeURIComponent(location.origin)}${initialHash}`;

  useEffect(() => {
    let active = true;
    const receive = async (event) => {
      if (event.source !== frame.current?.contentWindow || event.origin !== origin) return;
      if (event.data?.type === 'urbanova:navigate') {
        const hash = event.data.hash;
        if (/^#\/p\/[\w-]+(?:\/[\w-]+){0,2}$/.test(hash)) navigate(hash);
        else if (hash === '#/projects') navigate('#/dashboard');
        return;
      }
      if (event.data?.type !== 'urbanova:request') return;
      const { id, path, options } = event.data;
      try {
        const result = await api.workflow(path, options);
        if (active) event.source.postMessage({ type: 'urbanova:response', id, result }, origin);
      } catch (error) {
        if (active) event.source.postMessage({ type: 'urbanova:response', id,
          error: { message: error.message, status: error.status, detail: error.detail } }, origin);
      }
    };
    window.addEventListener('message', receive);
    return () => { active = false; window.removeEventListener('message', receive); };
  }, [origin]);

  useEffect(() => {
    if (!loaded) return;
    const hash = route.name === 'detective' ? '#/detective' : route.workflowHash || (route.projectId
      ? `#/p/${route.projectId}/${route.tab || 'overview'}` : '#/projects');
    frame.current?.contentWindow?.postMessage({ type: 'urbanova:route', hash }, origin);
  }, [route.name, route.projectId, route.tab, route.workflowHash, loaded, origin]);

  return <section aria-label="Project workflow" style={{ width: '100%' }}>
    {!loaded && <p role="status">Connecting to the project workflow...</p>}
    <iframe ref={frame} src={src} title="Urbanova projects and scientific analysis"
      onLoad={() => setLoaded(true)}
      style={{ width: '100%', minHeight: '85vh', border: 0, borderRadius: 12, background: '#fff' }} />
  </section>;
}
