"""Readiness checks of the engine service (S20 Step 3): /internal/ready and the startup check.

Each check is ok | degraded | fail with a short reason. None calls anything outside this process: AI providers are
checked by configuration only, data providers by the last outcome this process saw.
"""

from __future__ import annotations

import os
import shutil
import tempfile
import time
import uuid
from pathlib import Path

OK_OUTCOMES = {"success", "cache_hit", "offline"}  # offline is a setting, not a provider failure
RECENT_FAILURE_S = 3600


def _check(status: str, reason: str | None = None) -> dict:
    return {"status": status, "reason": reason}


def min_free_gb() -> float:
    try:
        return float(os.environ.get("URBANOVA_MIN_FREE_GB", "2"))
    except ValueError:
        return 2.0


def output_dir() -> Path:
    """Where analyses write before upload: URBANOVA_OUTPUT_ROOT if set, else the system temp folder."""
    return Path(os.environ.get("URBANOVA_OUTPUT_ROOT") or tempfile.gettempdir())


def check_tesseract() -> dict:
    from .. import ocr

    ok, why = ocr.available()
    return _check("ok", "Tesseract with Arabic and English") if ok else _check("degraded", f"{why} Scanned pages cannot be read.")


def check_config() -> dict:
    from .. import basis
    from ..settings import load_config

    try:
        for name in ("providers.json", "plans.json", "i18n_ar.json"):
            load_config(name)
        records = basis.all_records()
    except Exception as exc:  # noqa: BLE001 — any broken config file makes the engine unusable
        return _check("fail", f"A configuration file cannot be loaded: {exc}"[:300])
    missing = [i for i in ("interventions.optimise", "interventions.tree", "shape_model.enabled", "shape_model.min_probability") if not basis.get(i)]
    if missing or not records:
        return _check("fail", f"The basis is incomplete: missing {', '.join(missing) or 'all records'}.")
    return _check("ok", f"{len(records)} basis values loaded")


def check_shape_model() -> dict:
    from .. import shape_model

    if not shape_model.enabled():
        return _check("ok", "switched off (basis shape_model.enabled)")
    status, reason = shape_model.integrity()
    return _check("ok" if status == "ok" else "fail", reason)


def check_output_dir() -> dict:
    d = output_dir()
    probe = d / f".urbanova-ready-{uuid.uuid4().hex}"
    try:
        d.mkdir(parents=True, exist_ok=True)
        probe.write_text("ok", encoding="utf-8")
        probe.unlink()
    except OSError as exc:  # no path in the reason: the probe answer may be shown outside the server
        return _check("fail", f"The output folder (URBANOVA_OUTPUT_ROOT or the temp folder) is not writable: {exc.strerror or 'error'}")
    return _check("ok", "the output folder is writable")


def check_filestore() -> dict:
    """Local: the store folder is writable. S3: the bucket and credentials are configured (no call is made)."""
    from .filestore import from_env

    try:
        store = from_env()
    except ValueError as exc:
        return _check("fail", str(exc))
    ok, reason = store.writable()
    return _check("ok" if ok else "fail", f"{store.kind}: {reason}")


def check_temp_disk() -> dict:
    try:
        free = shutil.disk_usage(output_dir()).free / 1e9
    except OSError as exc:
        return _check("fail", f"Free disk space cannot be read: {exc.strerror or exc}")
    need = min_free_gb()
    if free < need:
        return _check("fail", f"{free:.1f} GB free, below the {need:g} GB minimum (URBANOVA_MIN_FREE_GB)")
    if free < 2 * need:
        return _check("degraded", f"{free:.1f} GB free, close to the {need:g} GB minimum")
    return _check("ok", f"{free:.0f} GB free")


def check_ai_providers() -> dict:
    from ..ai import llm

    ready = [p for p in llm.configured() if p["ready"]]
    if not llm.enabled() or not ready:
        return _check("degraded", "No AI provider is configured: AI endpoints give the automatic answers only.")
    return _check("ok", f"{len(ready)} AI model(s) configured: {', '.join(sorted({p['name'] for p in ready}))}")


def check_data_providers() -> dict:
    from ..ai.llm import DEFAULTS as AI_PROVIDERS
    from ..providers.base import last_outcomes, registry

    now, ids = time.time(), set(registry()) - set(AI_PROVIDERS)  # AI providers are checked by ai_providers
    seen = {k: v for k, v in last_outcomes().items() if k in ids}
    failing = sorted(k for k, (outcome, at) in seen.items() if outcome not in OK_OUTCOMES and now - at < RECENT_FAILURE_S)
    if failing:
        return _check("degraded", f"Last call failed in the past hour: {', '.join(failing)} (analyses report those modules as unavailable)")
    return _check("ok", "no data provider called yet" if not seen else f"last calls fine ({len(seen)} provider(s))")


CHECKS = {"tesseract": check_tesseract, "config": check_config, "shape_model": check_shape_model, "output_dir": check_output_dir,
          "filestore": check_filestore, "temp_disk": check_temp_disk, "ai_providers": check_ai_providers, "data_providers": check_data_providers}


def readiness() -> dict:
    """{"status": ok | degraded | fail, "checks": {name: {"status", "reason"}}}; a check that raises counts as fail."""
    checks = {}
    for name, fn in CHECKS.items():
        try:
            checks[name] = fn()
        except Exception as exc:  # noqa: BLE001 — a broken check must not break the probe
            checks[name] = _check("fail", f"The check itself failed: {exc}"[:300])
    statuses = {c["status"] for c in checks.values()}
    return {"status": "fail" if "fail" in statuses else "degraded" if "degraded" in statuses else "ok", "checks": checks}
