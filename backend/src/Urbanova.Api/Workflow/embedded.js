/* The dashboard owns authentication. Only its exact parent window may handle requests. */
"use strict";
const embeddedWorkflow = window.parent !== window && new URLSearchParams(location.search).get("embedded") === "1";
const workflowParentOrigin = new URLSearchParams(location.search).get("parentOrigin");
const workflowPending = new Map();
let workflowSequence = 0;
window.addEventListener("message", (event) => {
  if (!embeddedWorkflow || event.source !== window.parent || event.origin !== workflowParentOrigin) return;
  if (event.data?.type === "urbanova:route") {
    const hash = event.data.hash;
    if (/^#\/(?:projects|detective|p\/[\w-]+(?:\/[\w-]+){0,2})$/.test(hash) && location.hash !== hash) location.hash = hash;
    return;
  }
  if (event.data?.type !== "urbanova:response") return;
  const pending = workflowPending.get(event.data.id);
  if (!pending) return;
  workflowPending.delete(event.data.id);
  clearTimeout(pending.timer);
  if (event.data.error) {
    const error = new Error(event.data.error.message);
    error.data = event.data.error;
    pending.reject(error);
  } else pending.resolve(event.data.result);
});
window.addEventListener("hashchange", () => {
  if (embeddedWorkflow) window.parent.postMessage({ type: "urbanova:navigate", hash: location.hash }, workflowParentOrigin);
});
function workflowRequest(path, opts) {
  return new Promise((resolve, reject) => {
    const id = ++workflowSequence;
    const timer = setTimeout(() => {
      workflowPending.delete(id);
      reject(new Error("The workflow request timed out. Check the service and refresh to see its saved status."));
    }, 660000);
    workflowPending.set(id, { resolve, reject, timer });
    const form = opts.body instanceof FormData ? [...opts.body.entries()] : null;
    window.parent.postMessage({ type: "urbanova:request", id, path,
      options: { method: opts.method || (opts.body ? "POST" : "GET"),
        body: form ? undefined : opts.body, form, raw: Boolean(opts.raw) } }, workflowParentOrigin);
  }).then((r) => opts.raw ? new Response(r.payload, { status: r.status, headers: r.headers }) : r.payload);
}
