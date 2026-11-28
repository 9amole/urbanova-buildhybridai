"""One JSON log line per request (S20 Step 3).

Fields: time, request_id, method, route (the route template, never the full URL), status, duration_ms, job_id and
tenant_id (set by the routes after the request is validated) and module_timings (from S20 Step 4). Never logged: request
bodies, file contents, AI questions or answers, keys or results.
"""

from __future__ import annotations

import json
import logging
import time
from datetime import datetime, timezone

from fastapi import FastAPI, Request

log = logging.getLogger("urbanova.service.requests")


def line(request: Request, status: int, started: float) -> str:
    route = request.scope.get("route")
    state = request.state
    rec = {"time": datetime.now(timezone.utc).isoformat(timespec="milliseconds"), "request_id": getattr(state, "request_id", None),
           "method": request.method, "route": getattr(route, "path", None) or "unmatched", "status": status,
           "duration_ms": round((time.perf_counter() - started) * 1000), "job_id": getattr(state, "job_id", None),
           "tenant_id": getattr(state, "tenant_id", None)}
    timings = getattr(state, "module_timings", None)
    if timings:
        rec["module_timings"] = timings
    return json.dumps(rec, ensure_ascii=False)


def install(app: FastAPI) -> None:
    """Add the logging middleware. Install after errors.install(), so it wraps the request-id middleware and sees its id."""

    @app.middleware("http")
    async def _log_request(request: Request, call_next):
        started = time.perf_counter()
        try:
            response = await call_next(request)
        except Exception:
            log.info(line(request, 500, started))  # the traceback is logged by the error handler, with the request id
            raise
        log.info(line(request, response.status_code, started))
        return response


def tag(request: Request, tenant_id: str | None = None, job_id: str | None = None) -> None:
    """Put the ids of a validated request on its log line."""
    if tenant_id:
        request.state.tenant_id = tenant_id
    if job_id:
        request.state.job_id = job_id
