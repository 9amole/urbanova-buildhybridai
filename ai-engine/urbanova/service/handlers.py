"""What each service endpoint does, as plain functions on validated envelopes (no HTTP here).

Used by scripts/make_service_examples.py to produce the examples from real code, and by the live routes (S20 Steps 4–6).
The AI functions mirror the prototype app's routes (urbanova/api.py) so both give the same answers.
"""

from __future__ import annotations

import contextlib
import hashlib
import mimetypes
import time
from pathlib import Path
from typing import Any

from .. import engine, explain, recording
from ..ai import bundle_from_result, chat_turn, comparison_from_result, generate_insights
from ..ai import answer_question, llm
from ..engine.contract import CONTRACT_VERSION
from .models import AnalyseRequest, AskRequest, ChatRequest, InsightsRequest, WhatIfApplyRequest, WhatIfParseRequest

AI_OFF_MESSAGE = "AI is switched off for this call: describe the change with the form instead (what-if mode 'apply')."


@contextlib.contextmanager
def engine_call(tenant_id: str | None):
    """Every service call runs inside this (S20 Step 2b): provider and AI call logs go to memory, never to the prototype's
    SQLite database, and AI answers are cached only for this tenant. Nothing about the client is kept on the engine."""
    with recording.use(recording.MemoryRecorder()), llm.cache_scope(tenant_id):
        yield


def _result_dict(model) -> dict:
    return model.model_dump(mode="json")


def fallback_reason(ai_allowed: bool, local_only: bool) -> str:
    """Why the automatic answer was given instead of an AI one."""
    if not ai_allowed:
        return "ai_disabled"
    if local_only and not llm.available(True):
        return "local_only_unavailable"
    if not llm.available(local_only):
        return "ai_quota"
    return "ai_failed"


# ------------------------------------------------------------------ analyse
def media_type(path: Path) -> str:
    return {".tif": "image/tiff", ".tiff": "image/tiff", ".geojson": "application/geo+json", ".png": "image/png",
            ".json": "application/json", ".csv": "text/csv", ".html": "text/html", ".pdf": "application/pdf"}.get(path.suffix.lower()) or mimetypes.guess_type(path.name)[0] or "application/octet-stream"


def list_files(out_dir: Path) -> list[dict[str, Any]]:
    """Every file the engine wrote, relative to out_dir, with size and sha256 (sorted, so the list is stable)."""
    rows = []
    for p in sorted(x for x in out_dir.rglob("*") if x.is_file()):
        h = hashlib.sha256()
        with open(p, "rb") as fh:
            for chunk in iter(lambda: fh.read(1 << 20), b""):
                h.update(chunk)
        rows.append({"path": p.relative_to(out_dir).as_posix(), "media_type": media_type(p), "bytes": p.stat().st_size, "sha256": h.hexdigest()})
    return rows


def analyse_into(env: AnalyseRequest, out_dir: Path) -> dict[str, Any]:
    """Run the analysis into out_dir and build the response envelope (files are listed, not uploaded, here)."""
    request = env.request.model_dump(mode="json", exclude_unset=True)
    t0 = time.perf_counter()
    with engine_call(env.tenant_id):
        result = engine.analyse(request, out_dir)
    total = time.perf_counter() - t0
    return {"job_id": str(env.job_id), "contract_version": CONTRACT_VERSION, "result": result, "files": list_files(out_dir),
            "timings": {"total_s": round(total, 1), "modules": {}}}


def analyse_job(env: AnalyseRequest, out_dir: Path, token, store, raw_request: dict | None = None) -> dict[str, Any]:
    """The live analyse endpoint's work (S20 Step 4): run the analysis into out_dir, then put every file in the FileStore
    under output_prefix. A cancelled run (token) uploads nothing; a failed or cancelled upload removes what it put.
    `raw_request` is the request JSON as received, so the result equals a library call on the same JSON."""
    request = raw_request if raw_request is not None else env.request.model_dump(mode="json", exclude_unset=True)
    timings: dict[str, float] = {}
    t0 = time.perf_counter()
    with engine_call(env.tenant_id):
        result = engine.analyse(request, out_dir, cancel=token, timings=timings)
    total = time.perf_counter() - t0
    token.check()  # stopped after the last module: upload nothing
    files = list_files(out_dir)
    try:
        for f in files:
            token.check()
            store.put(f"{env.output_prefix}/{f['path']}", out_dir / f["path"], f["media_type"], f["sha256"])
    except BaseException:
        try:
            store.delete_prefix(env.output_prefix)
        except Exception:  # noqa: BLE001 — the original error is the one to report
            pass
        raise
    return {"job_id": str(env.job_id), "contract_version": CONTRACT_VERSION, "result": result, "files": files,
            "timings": {"total_s": round(total, 1), "modules": timings}}


def design_or_422(result: dict, design_id: str | None) -> None:
    """An unknown design_id is the caller's mistake: 422 at ["design_id"], not a server error."""
    if design_id is not None and not any(d.get("design_id") == design_id for d in result.get("designs") or []):
        from ..engine.api import EngineInputError

        raise EngineInputError([{"loc": ["design_id"], "msg": f"No design {design_id!r} in this result."}])


def report_job(env, raw: dict, out_dir: Path, store) -> dict[str, Any]:
    """The report endpoint's work (S20 Step 6): render the report from the stored result and request (no database),
    then put every file in the FileStore under output_prefix. A failed upload removes what it put."""
    from .. import report

    result, request = raw["result"], raw["request"]
    design_or_422(result, env.design_id)
    inputs = report.inputs_from_result(result, request, env.design_id, env.project.model_dump(), raw.get("insights"))
    report.render(inputs, out_dir, env.lang)
    files = list_files(out_dir)
    try:
        for f in files:
            store.put(f"{env.output_prefix}/{f['path']}", out_dir / f["path"], f["media_type"], f["sha256"])
    except BaseException:
        try:
            store.delete_prefix(env.output_prefix)
        except Exception:  # noqa: BLE001 — the original error is the one to report
            pass
        raise
    return {"files": files}


# ------------------------------------------------------------------ AI
def insights(env: InsightsRequest) -> dict[str, Any]:
    with engine_call(env.tenant_id):
        return _insights(env)


def _insights(env: InsightsRequest) -> dict[str, Any]:
    design_or_422(env.result.model_dump(mode="json"), env.design_id)
    bundle = bundle_from_result(_result_dict(env.result), env.design_id)
    out = generate_insights(bundle, env.ai_allowed, env.local_only)
    if out.get("generated_by") != "ai":
        out = {**out, "fallback_reason": fallback_reason(env.ai_allowed, env.local_only)}
    return out


def ask(env: AskRequest) -> dict[str, Any]:
    with engine_call(env.tenant_id):
        return _ask(env)


def _ask(env: AskRequest) -> dict[str, Any]:
    design_or_422(env.result.model_dump(mode="json"), env.design_id)
    q = env.question
    if explain.PREDICTION.search(q):
        return {**explain.answer(q, {}), "generated_by": "rule", "refusal": "prediction"}  # never a model
    bundle = bundle_from_result(_result_dict(env.result), env.design_id)
    ai = answer_question(bundle, q, env.ai_allowed, env.local_only)
    if ai and ai.get("answer"):
        return ai
    return {**explain.answer(q, bundle), "generated_by": "fallback", "fallback_reason": fallback_reason(env.ai_allowed, env.local_only)}


def chat(env: ChatRequest) -> dict[str, Any]:
    with engine_call(env.tenant_id):
        return _chat(env)


def _chat(env: ChatRequest) -> dict[str, Any]:
    design_or_422(env.result.model_dump(mode="json"), env.design_id)
    result = _result_dict(env.result)
    bundle = bundle_from_result(result, env.design_id)
    history = [t.model_dump() for t in env.history]
    out = chat_turn(bundle, env.question, history, env.ai_allowed, env.local_only, comparison_from_result(result), env.site_name)
    if out.get("generated_by") == "fallback":
        out = {**out, "fallback_reason": fallback_reason(env.ai_allowed, env.local_only)}
    return out


def what_if_parse(env: WhatIfParseRequest) -> dict[str, Any]:
    with engine_call(env.tenant_id):
        return _what_if_parse(env)


def _what_if_parse(env: WhatIfParseRequest) -> dict[str, Any]:
    if not env.ai_allowed:
        return {"generated_by": "fallback", "fallback_reason": "ai_disabled", "request": None, "description": None, "message": AI_OFF_MESSAGE}
    from ..ai import change

    if not llm.available(env.local_only):
        return {"generated_by": "fallback", "fallback_reason": fallback_reason(True, env.local_only), "request": None, "description": None,
                "message": "No AI model is available right now: use the form instead (what-if mode 'apply')."}
    try:
        out = change.parse(env.text, env.hotspot_numbers, env.local_only)
    except change.ChangeParseError as exc:
        return {"generated_by": "ai", "request": None, "description": None, "message": str(exc)}
    return {"generated_by": "ai", **out}


def what_if_apply(env: WhatIfApplyRequest) -> dict[str, Any]:
    with engine_call(env.tenant_id):
        return _what_if_apply(env)


def _what_if_apply(env: WhatIfApplyRequest) -> dict[str, Any]:
    return engine.propose_change(env.design, env.site.model_dump(mode="json", exclude_none=True), env.request, env.hotspots)
