"""One error shape for every failure (contract 2.0, S20 plan §3.8) and the handlers that produce it."""

from __future__ import annotations

import logging
import re
import uuid
from typing import Any

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from starlette.exceptions import HTTPException as StarletteHTTPException

from ..engine.api import EngineInputError

log = logging.getLogger("urbanova.service")

# code -> (HTTP status, retryable)
CODES: dict[str, tuple[int, bool]] = {
    "bad_json": (400, False), "unauthorised": (401, False), "not_found": (404, False), "job_running": (409, False),
    "too_large": (413, False), "unsupported_file": (415, False), "invalid_request": (422, False), "rate_limited": (429, True),
    "cancelled": (499, False), "internal": (500, False), "not_implemented": (501, False), "busy": (503, True),
    "not_ready": (503, True), "deadline": (504, True),
}
RETRY_AFTER_S = {"busy": 30, "not_ready": 30, "rate_limited": 30, "deadline": 60}
REQUEST_ID = re.compile(r"^[A-Za-z0-9._:-]{1,64}$")


class ServiceError(Exception):
    def __init__(self, code: str, message: str, details: list[dict[str, Any]] | None = None, retry_after: int | None = None):
        super().__init__(message)
        self.code, self.message, self.details = code, message, details or []
        self.retry_after = retry_after if retry_after is not None else RETRY_AFTER_S.get(code)


def request_id(request: Request) -> str:
    return getattr(request.state, "request_id", None) or "-"


def body(code: str, message: str, details: list[dict[str, Any]] | None = None, req_id: str | None = None) -> dict:
    return {"error": {"code": code, "message": message, "details": [{"loc": [str(p) if not isinstance(p, int) else p for p in d.get("loc", [])],
                                                                      "msg": str(d.get("msg", ""))} for d in details or []],
                      "request_id": req_id, "retryable": CODES[code][1]}}


def respond(code: str, message: str, details: list[dict[str, Any]] | None = None, req_id: str | None = None, retry_after: int | None = None) -> JSONResponse:
    headers = {"Retry-After": str(retry_after)} if retry_after else {}
    if req_id:
        headers["X-Request-Id"] = req_id
    return JSONResponse(body(code, message, details, req_id), status_code=CODES[code][0], headers=headers)


def engine_errors(exc: EngineInputError, prefix: list | None = None) -> list[dict[str, Any]]:
    return [{"loc": list(prefix or []) + list(e.get("loc", [])), "msg": e.get("msg", "")} for e in exc.errors]


def install(app: FastAPI) -> None:
    @app.middleware("http")
    async def _request_id(request: Request, call_next):
        given = request.headers.get("X-Request-Id", "")
        request.state.request_id = given if REQUEST_ID.match(given) else uuid.uuid4().hex
        response = await call_next(request)
        response.headers["X-Request-Id"] = request.state.request_id
        return response

    @app.exception_handler(ServiceError)
    async def _service_error(request: Request, exc: ServiceError):
        return respond(exc.code, exc.message, exc.details, request_id(request), exc.retry_after)

    @app.exception_handler(EngineInputError)
    async def _engine_input(request: Request, exc: EngineInputError):
        return respond("invalid_request", "The request is not valid.", engine_errors(exc), request_id(request))

    @app.exception_handler(RequestValidationError)
    async def _validation(request: Request, exc: RequestValidationError):
        errs = exc.errors()
        if any(e.get("type") == "json_invalid" for e in errs):
            return respond("bad_json", "The body is not valid JSON.", [], request_id(request))
        details = [{"loc": [p for p in e.get("loc", []) if p != "body"], "msg": e.get("msg", "")} for e in errs]
        return respond("invalid_request", "The request is not valid.", details, request_id(request))

    @app.exception_handler(StarletteHTTPException)
    async def _http(request: Request, exc: StarletteHTTPException):
        code = "not_found" if exc.status_code in (404, 405) else "bad_json" if exc.status_code == 400 else "internal"
        return respond(code, "No such endpoint." if code == "not_found" else str(exc.detail), [], request_id(request))

    @app.exception_handler(Exception)
    async def _unexpected(request: Request, exc: Exception):
        log.exception("unexpected error (request_id=%s)", request_id(request))  # detail only in the logs
        return respond("internal", "Unexpected error in the engine service.", [], request_id(request))
