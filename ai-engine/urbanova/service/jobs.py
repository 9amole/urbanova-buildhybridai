"""Running analyses in the engine service (S20 Step 4): a concurrency limit, a guard against running one job twice,
and a cancel token with a deadline that the engine checks before each module."""

from __future__ import annotations

import os
import threading
import time

from ..engine.api import AnalysisCancelled
from .errors import ServiceError


def _env_number(name: str, default: float) -> float:
    try:
        return float(os.environ.get(name, str(default)))
    except ValueError:
        return default


def max_analyses() -> int:
    return max(1, int(_env_number("URBANOVA_SERVICE_MAX_ANALYSES", 2)))


def max_light() -> int:
    """Quick calls (extract, AI, report) running at once (S20 Step 5)."""
    return max(1, int(_env_number("URBANOVA_SERVICE_MAX_LIGHT", 8)))


def extract_ocr_s() -> float:
    """Time for reading scanned pages by OCR in one extract-rules call; later pages are reported as not read."""
    return max(1.0, _env_number("URBANOVA_EXTRACT_OCR_S", 50))


def extract_deadline_s() -> float:
    """Hard deadline of one quick call (extract, AI, report): 60 s by default, then 504."""
    return max(1.0, _env_number("URBANOVA_EXTRACT_DEADLINE_S", 60))


def deadline_s() -> float:
    """Hard deadline of one analysis, 14 minutes by default (the backend worker waits 15, ADR-003)."""
    return max(1.0, _env_number("URBANOVA_ANALYSE_DEADLINE_S", 840))


class Slots:
    """A non-blocking limit on analyses running at once. A slot is released only when the worker thread really ends."""

    def __init__(self, limit: int):
        self.limit, self.used, self._lock = limit, 0, threading.Lock()

    def take(self) -> None:
        with self._lock:
            if self.used >= self.limit:
                raise ServiceError("busy", f"The engine is running its maximum of {self.limit} analyses; retry after Retry-After seconds.")
            self.used += 1

    def release(self) -> None:
        with self._lock:
            self.used = max(0, self.used - 1)


class Running:
    """Job ids in progress: the same job_id twice at once gets 409 (the backend's lease already prevents it; a second guard)."""

    def __init__(self):
        self.ids: set[str] = set()
        self._lock = threading.Lock()

    def add(self, job_id: str) -> None:
        with self._lock:
            if job_id in self.ids:
                raise ServiceError("job_running", f"Job {job_id} is already running in this engine.")
            self.ids.add(job_id)

    def discard(self, job_id: str) -> None:
        with self._lock:
            self.ids.discard(job_id)


class CancelToken:
    """Set by the service when the caller went away or the deadline passed; engine.analyse() calls check() before each module."""

    def __init__(self, deadline_seconds: float):
        self.deadline = time.monotonic() + deadline_seconds
        self.reason: str | None = None
        self._event = threading.Event()

    def cancel(self, reason: str) -> None:
        if not self._event.is_set():
            self.reason = reason
            self._event.set()

    @property
    def cancelled(self) -> bool:
        return self._event.is_set()

    def expired(self) -> bool:
        return time.monotonic() >= self.deadline

    def check(self) -> None:
        if self.expired():
            self.cancel("deadline")
        if self.cancelled:
            raise AnalysisCancelled(self.reason or "cancelled")
