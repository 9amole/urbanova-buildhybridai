"""The engine service app (contract 2.0). In S20 Step 1 only mock mode answers the work routes; live mode returns 501 until
Steps 4–6 wire them to the engine. /internal/health always answers.
"""

from __future__ import annotations

import asyncio
import contextlib
import json
import os
import shutil
import tempfile
from pathlib import Path
from typing import Annotated, Any

from fastapi import Depends, FastAPI, File, Form, Request, UploadFile
from pydantic import ValidationError

from .. import __version__ as ENGINE_VERSION
from ..engine import api as engine_api
from ..engine.contract import CONTRACT_VERSION, ErrorBody, Site
from . import errors, filestore, jobs, mock, request_log
from .filestore import FileStoreError
from .request_log import tag
from .auth import load_keys, require_key
from .errors import ServiceError
from .models import (AiAnswer, AnalyseRequest, AnalyseResponse, AskRequest, ChatRequest, ExtractPlanResponse, ExtractRulesResponse,
                     HealthResponse, InsightsRequest, ReadyResponse, ReportRequest, ReportResponse, TENANT_PATTERN, WhatIfApplyRequest,
                     WhatIfApplyResponse, WhatIfParseRequest, WhatIfParseResponse)

PREFIX = "/internal/v2"
MAX_UPLOAD_MB = float(os.environ.get("URBANOVA_MAX_UPLOAD_MB", "25"))
MAX_JSON_MB = float(os.environ.get("URBANOVA_MAX_JSON_MB", "10"))
ERRORS = {s: {"model": ErrorBody} for s in (400, 401, 409, 413, 415, 422, 500, 501, 503, 504)}


def _mode() -> str:
    m = os.environ.get("URBANOVA_SERVICE_MODE", "live").strip().lower()
    if m not in ("live", "mock"):
        raise ValueError("URBANOVA_SERVICE_MODE must be 'live' or 'mock'.")
    return m


CACHE_SWEEP_EVERY_S = 3600
POLL_S = 2.0  # how often a running analysis checks the deadline and whether the caller is still there


def _ignore_result(task) -> None:
    """Read a stopped job's outcome so asyncio does not warn about an unread exception."""
    if not task.cancelled():
        task.exception()


@contextlib.asynccontextmanager
async def _lifespan(app: FastAPI):
    """Remove expired AI answers at startup and every hour (S20 Step 2b)."""
    from ..ai import llm

    async def sweep_forever():
        while True:
            await asyncio.to_thread(llm.sweep_cache)
            await asyncio.sleep(CACHE_SWEEP_EVERY_S)

    task = asyncio.create_task(sweep_forever())
    try:
        yield
    finally:
        task.cancel()


def create_app(mode: str | None = None, keys: list[str] | None = None) -> FastAPI:
    """Build the service. `keys` defaults to URBANOVA_SERVICE_KEYS (see auth.load_keys)."""
    app = FastAPI(title="URBANOVA engine service", version=CONTRACT_VERSION, lifespan=_lifespan,
                  description="Private internal service called by the backend's job worker (ADR-003). Every route except "
                              "/internal/health needs the X-Service-Key header. Errors always use ErrorBody.",
                  docs_url="/internal/docs" if os.environ.get("URBANOVA_SERVICE_DOCS") == "on" else None, redoc_url=None,
                  openapi_url="/internal/openapi.json" if os.environ.get("URBANOVA_SERVICE_DOCS") == "on" else None)
    app.state.mode = mode or _mode()
    app.state.keys = keys if keys is not None else load_keys()
    app.state.slots, app.state.running = jobs.Slots(jobs.max_analyses()), jobs.Running()
    app.state.light = jobs.Slots(jobs.max_light())
    app.state.store = filestore.from_env()
    errors.install(app)

    @app.middleware("http")
    async def _size_limit(request: Request, call_next):
        limit = MAX_UPLOAD_MB if request.headers.get("content-type", "").startswith("multipart/") else MAX_JSON_MB
        try:
            size = int(request.headers.get("content-length") or 0)
        except ValueError:
            size = 0
        if size > limit * 1024 * 1024:
            return errors.respond("too_large", f"The body is larger than {limit:g} MB.", [], errors.request_id(request))
        return await call_next(request)

    request_log.install(app)  # outermost: every request is logged once, including refused ones

    keyed = [Depends(require_key)]

    def is_mock() -> bool:
        return app.state.mode == "mock"

    def not_yet(name: str):
        raise ServiceError("not_implemented", f"{name} is not available in live mode yet (S20 Steps 4–6); run the service with URBANOVA_SERVICE_MODE=mock.")

    # ------------------------------------------------------------------ probes
    @app.get("/internal/health", response_model=HealthResponse, tags=["probes"], summary="Liveness (no key)")
    def health() -> dict:
        return {"status": "ok", "engine_version": ENGINE_VERSION, "contract_version": CONTRACT_VERSION, "mode": app.state.mode}

    @app.get("/internal/ready", response_model=ReadyResponse, responses=ERRORS, dependencies=keyed, tags=["probes"], summary="Readiness checks")
    async def ready(request: Request):
        if is_mock():
            await mock.scenario(request)
            return mock.answer(request, "ready.json")
        from .ready import readiness

        out = await asyncio.to_thread(readiness)
        if out["status"] == "fail":
            failed = [{"loc": ["checks", k], "msg": c["reason"] or "fail"} for k, c in out["checks"].items() if c["status"] == "fail"]
            raise ServiceError("not_ready", "A required dependency of the engine is not working.", failed)
        return out

    # ------------------------------------------------------------------ analyse
    @app.post(f"{PREFIX}/analyse", response_model=None, responses={200: {"model": AnalyseResponse}, **ERRORS}, dependencies=keyed, tags=["analysis"],
              summary="Run an analysis job (deadline 14 min)")
    async def analyse(env: AnalyseRequest, request: Request):
        tag(request, env.tenant_id, str(env.job_id))
        if is_mock():
            await mock.scenario(request)
        # The request exactly as the backend sent it (not re-serialised from the model, which turns 35 into 35.0): the engine
        # then sees the same input as a library call, so the input fingerprint and every value are identical.
        raw = (await request.json())["request"]
        try:
            engine_api.validate_request(raw)
        except engine_api.EngineInputError as exc:
            raise ServiceError("invalid_request", "The analysis request is not valid.", errors.engine_errors(exc, ["request"]))
        if is_mock():
            name = "analyse.response.nc01.json" if raw.get("request_id") == mock.example("analyse.request.nc01.json")["request"].get("request_id") \
                else "analyse.response.sample_site.json"
            return mock.answer(request, name, job_id=str(env.job_id))
        return await _run_analysis(env, raw, request)

    async def _run_analysis(env: AnalyseRequest, raw: dict, request: Request):
        """Run one job in a worker thread under the deadline; stop it when the caller goes away (S20 Step 4)."""
        from .handlers import analyse_job
        from .ready import output_dir

        job_id = str(env.job_id)
        app.state.slots.take()  # 503 busy when full
        try:
            app.state.running.add(job_id)  # 409 job_running for a duplicate
        except ServiceError:
            app.state.slots.release()
            raise
        token = jobs.CancelToken(jobs.deadline_s())
        try:
            tmp = Path(tempfile.mkdtemp(prefix="urbanova_job_", dir=output_dir()))
        except OSError:
            app.state.running.discard(job_id)
            app.state.slots.release()
            raise ServiceError("not_ready", "The engine cannot create its work folder (URBANOVA_OUTPUT_ROOT).")

        def work():
            try:
                return analyse_job(env, tmp, token, app.state.store, raw)
            finally:  # the slot is held until the thread really ends, even after a 504
                shutil.rmtree(tmp, ignore_errors=True)
                app.state.slots.release()

        task = asyncio.ensure_future(asyncio.to_thread(work))
        try:
            while not task.done():
                await asyncio.wait({task}, timeout=POLL_S)
                if task.done():
                    break
                if token.expired():
                    token.cancel("deadline")
                elif await request.is_disconnected():
                    token.cancel("client_gone")
                if token.cancelled:
                    task.add_done_callback(_ignore_result)  # it stops at the next module boundary and cleans up
                    break
            if not task.done():
                raise engine_api.AnalysisCancelled(token.reason or "cancelled")
            out = task.result()
        except engine_api.AnalysisCancelled as exc:
            if exc.reason == "deadline":
                raise ServiceError("deadline", f"The analysis did not finish within {jobs.deadline_s():g} s and was stopped.")
            from fastapi.responses import Response

            return Response(status_code=499)  # the caller went away: logged as 499, nobody receives it
        except FileStoreError as exc:
            raise ServiceError("not_ready", str(exc))
        finally:
            app.state.running.discard(job_id)
        request.state.module_timings = out["timings"]["modules"]
        return out

    async def _quick_call(request: Request, tenant_id: str, fn):
        """Run one quick engine call (extract now, AI and report in Step 6) in a worker thread: a quick-call slot
        (503 busy when full), the tenant's logs and AI cache (handlers.engine_call), and a hard deadline (504)."""
        from .handlers import engine_call

        app.state.light.take()

        def work():
            try:
                with engine_call(tenant_id):
                    return fn()
            finally:  # held until the thread really ends, even after a 504
                app.state.light.release()

        task = asyncio.ensure_future(asyncio.to_thread(work))
        try:
            return await asyncio.wait_for(asyncio.shield(task), timeout=jobs.extract_deadline_s())
        except asyncio.TimeoutError:
            task.add_done_callback(_ignore_result)
            raise ServiceError("deadline", f"The call did not finish within {jobs.extract_deadline_s():g} s.")

    # ------------------------------------------------------------------ extraction
    async def _upload(file: UploadFile) -> bytes:
        content = await file.read(int(MAX_UPLOAD_MB * 1024 * 1024) + 1)
        if len(content) > MAX_UPLOAD_MB * 1024 * 1024:
            raise ServiceError("too_large", f"The file is larger than {MAX_UPLOAD_MB:g} MB.")
        return content

    def _tenant(tenant_id: str) -> None:
        import re

        if not re.match(TENANT_PATTERN, tenant_id or ""):
            raise ServiceError("invalid_request", "tenant_id is not valid.", [{"loc": ["tenant_id"], "msg": f"must match {TENANT_PATTERN}"}])

    def _file_type(filename: str, content: bytes, category: str) -> None:
        from .. import files

        try:
            files.validate_upload(filename, content, category)
        except files.UploadError as exc:
            raise ServiceError("unsupported_file", str(exc), [{"loc": ["file"], "msg": str(exc)}])

    @app.post(f"{PREFIX}/extract-plan", response_model=None, responses={200: {"model": ExtractPlanResponse}, **ERRORS}, dependencies=keyed,
              tags=["extraction"], summary="Drawing (GeoJSON or DXF) to reviewable features (within 60 s)")
    async def extract_plan(request: Request, file: Annotated[UploadFile, File(description="GeoJSON or DXF drawing")],
                           site: Annotated[str, Form(description="The site as JSON: {latitude, longitude, boundary?}")],
                           tenant_id: Annotated[str, Form()], epsg: Annotated[str | None, Form(description="EPSG code of a DXF, e.g. 32636")] = None):
        _tenant(tenant_id)
        tag(request, tenant_id)
        try:
            site_obj = json.loads(site)
            Site.model_validate(site_obj)
        except (ValueError, ValidationError) as exc:
            raise ServiceError("invalid_request", "site must be JSON with latitude, longitude and an optional boundary.", [{"loc": ["site"], "msg": str(exc)[:300]}])
        content = await _upload(file)
        _file_type(file.filename or "upload", content, "urban_plan")
        if not is_mock():
            from ..engine import extract_plan as engine_extract_plan

            name = file.filename or "upload"
            return await _quick_call(request, tenant_id, lambda: engine_extract_plan(name, content, site_obj, epsg or None))
        await mock.scenario(request)
        return mock.answer(request, "extract_plan.response.json")

    @app.post(f"{PREFIX}/extract-rules", response_model=None, responses={200: {"model": ExtractRulesResponse}, **ERRORS}, dependencies=keyed,
              tags=["extraction"], summary="Planning document (PDF, English or Arabic, scans by OCR) to rule candidates (within 60 s)")
    async def extract_rules(request: Request, file: Annotated[UploadFile, File(description="PDF planning document")], tenant_id: Annotated[str, Form()]):
        _tenant(tenant_id)
        tag(request, tenant_id)
        content = await _upload(file)
        _file_type(file.filename or "upload", content, "planning_document")
        if not is_mock():
            from ..engine import extract_rules as engine_extract_rules

            name = file.filename or "upload"
            return await _quick_call(request, tenant_id, lambda: engine_extract_rules(name, content, max_seconds=jobs.extract_ocr_s()))
        await mock.scenario(request)
        return mock.answer(request, "extract_rules.response.json")

    # ------------------------------------------------------------------ AI (60 s each)
    @app.post(f"{PREFIX}/ai/insights", response_model=None, responses={200: {"model": AiAnswer}, **ERRORS}, dependencies=keyed, tags=["ai"])
    async def ai_insights(env: InsightsRequest, request: Request):
        tag(request, env.tenant_id)
        if not is_mock():
            from . import handlers

            return await _quick_call(request, env.tenant_id, lambda: handlers._insights(env))
        await mock.scenario(request)
        return mock.answer(request, "ai_insights.response.json")

    @app.post(f"{PREFIX}/ai/ask", response_model=None, responses={200: {"model": AiAnswer}, **ERRORS}, dependencies=keyed, tags=["ai"])
    async def ai_ask(env: AskRequest, request: Request):
        tag(request, env.tenant_id)
        if not is_mock():
            from . import handlers

            return await _quick_call(request, env.tenant_id, lambda: handlers._ask(env))
        await mock.scenario(request)
        return mock.answer(request, "ai_ask.response.json")

    @app.post(f"{PREFIX}/ai/chat", response_model=None, responses={200: {"model": AiAnswer}, **ERRORS}, dependencies=keyed, tags=["ai"])
    async def ai_chat(env: ChatRequest, request: Request):
        tag(request, env.tenant_id)
        if not is_mock():
            from . import handlers

            return await _quick_call(request, env.tenant_id, lambda: handlers._chat(env))
        await mock.scenario(request)
        from ..ai.chat import asks_about_other_site

        other = asks_about_other_site(env.question, env.site_name)
        return mock.answer(request, "ai_chat.response.other_site.json" if other else "ai_chat.response.json")

    @app.post(f"{PREFIX}/ai/what-if", response_model=None, responses={200: {"model": WhatIfParseResponse | WhatIfApplyResponse}, **ERRORS},
              dependencies=keyed, tags=["ai"], summary="mode 'parse': sentence to a structured change (AI); mode 'apply': change a copy of the design (no AI)")
    async def ai_what_if(env: Annotated[WhatIfParseRequest | WhatIfApplyRequest, _discriminated()], request: Request):
        tag(request, env.tenant_id)
        if not is_mock():
            from . import handlers

            fn = handlers._what_if_parse if env.mode == "parse" else handlers._what_if_apply
            return await _quick_call(request, env.tenant_id, lambda: fn(env))
        await mock.scenario(request)
        return mock.answer(request, f"ai_what_if.{env.mode}.response.json")

    # ------------------------------------------------------------------ report
    @app.post(f"{PREFIX}/report", response_model=None, responses={200: {"model": ReportResponse}, **ERRORS}, dependencies=keyed, tags=["report"],
              summary="Report PDF and HTML in English or Arabic, written to the FileStore (within 60 s)")
    async def report(env: ReportRequest, request: Request):
        tag(request, env.tenant_id)
        if not is_mock():
            from .handlers import report_job
            from .ready import output_dir

            raw = await request.json()  # the stored result and request exactly as sent

            def run_report():
                try:
                    tmp = Path(tempfile.mkdtemp(prefix="urbanova_report_", dir=output_dir()))
                except OSError:
                    raise FileStoreError("The engine cannot create its work folder (URBANOVA_OUTPUT_ROOT).")
                try:
                    return report_job(env, raw, tmp, app.state.store)
                finally:
                    shutil.rmtree(tmp, ignore_errors=True)

            try:
                return await _quick_call(request, env.tenant_id, run_report)
            except FileStoreError as exc:
                raise ServiceError("not_ready", str(exc))
        await mock.scenario(request)
        return mock.answer(request, f"report.response.{env.lang}.json")

    return app


def _discriminated() -> Any:
    from pydantic import Field

    return Field(discriminator="mode")
