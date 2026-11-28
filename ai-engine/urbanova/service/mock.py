"""Mock mode (URBANOVA_SERVICE_MODE=mock): real request checks, canned answers from examples/service/.

Every route checks auth and the request exactly as the live service does (same models, same engine input checks, same
error codes), then returns the matching example instead of running the engine. X-Mock-Scenario lets the backend test
its error and retry handling: error_422 | error_503 | error_504 | slow (5 s delay, then the normal answer).
"""

from __future__ import annotations

import asyncio
import json
import os
from functools import lru_cache
from pathlib import Path

from fastapi import Request
from fastapi.responses import JSONResponse

from .errors import ServiceError

SCENARIOS = ("error_422", "error_503", "error_504", "slow")
SLOW_S = 5.0


def examples_dir() -> Path:
    env = os.environ.get("URBANOVA_SERVICE_EXAMPLES")
    return Path(env) if env else Path(__file__).resolve().parents[2] / "examples" / "service"


@lru_cache(maxsize=64)
def _load(name: str) -> str:
    path = examples_dir() / name
    if not path.is_file():
        raise ServiceError("not_ready", f"Mock example {name} is missing; run scripts/make_service_examples.py.")
    return path.read_text(encoding="utf-8")


def example(name: str) -> dict:
    return json.loads(_load(name))


async def scenario(request: Request) -> None:
    """Apply X-Mock-Scenario before the normal answer."""
    s = request.headers.get("X-Mock-Scenario")
    if not s:
        return
    if s not in SCENARIOS:
        raise ServiceError("invalid_request", f"Unknown X-Mock-Scenario '{s}'. Use one of: {', '.join(SCENARIOS)}.",
                           [{"loc": ["header", "X-Mock-Scenario"], "msg": "unknown scenario"}])
    if s == "slow":
        await asyncio.sleep(SLOW_S)
        return
    canned = example({"error_422": "error.422.json", "error_503": "error.503.json", "error_504": "error.504.json"}[s])["error"]
    raise ServiceError(canned["code"], canned["message"], canned.get("details"))


def answer(request: Request, name: str, **replace) -> JSONResponse:
    """The example response, with fields of the request echoed where the real service would echo them (e.g. job_id)."""
    data = example(name)
    data.update(replace)
    return JSONResponse(data, headers={"X-Mock": "true"})
