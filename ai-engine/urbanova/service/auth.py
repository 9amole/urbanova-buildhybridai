"""Service authentication: X-Service-Key, one or two keys (two during a rotation), compared in constant time.

Keys come only from the environment (URBANOVA_SERVICE_KEYS, comma-separated) and are never logged or echoed.
"""

from __future__ import annotations

import hmac
import os

from fastapi import Request

from .errors import ServiceError

MIN_KEY_LENGTH = 32
HEADER = "X-Service-Key"


class KeyConfigError(ValueError):
    pass


def load_keys(raw: str | None = None) -> list[str]:
    """The configured keys. Raises KeyConfigError (without the key text) when none is set or one is too short or there are more than two."""
    raw = os.environ.get("URBANOVA_SERVICE_KEYS", "") if raw is None else raw
    keys = [k.strip() for k in raw.split(",") if k.strip()]
    if not keys:
        raise KeyConfigError("URBANOVA_SERVICE_KEYS is not set: the service needs at least one key.")
    if len(keys) > 2:
        raise KeyConfigError("URBANOVA_SERVICE_KEYS holds more than two keys; use one, or two during a rotation.")
    if any(len(k) < MIN_KEY_LENGTH for k in keys):
        raise KeyConfigError(f"Every key in URBANOVA_SERVICE_KEYS must be at least {MIN_KEY_LENGTH} characters.")
    return keys


def key_matches(given: str | None, keys: list[str]) -> bool:
    if not given:
        return False
    g = given.encode()
    # Compare against every key (no early exit) so timing does not reveal which one matched.
    return any([hmac.compare_digest(g, k.encode()) for k in keys])


def require_key(request: Request) -> None:
    """FastAPI dependency for every route except /internal/health."""
    if not key_matches(request.headers.get(HEADER), request.app.state.keys):
        raise ServiceError("unauthorised", f"Missing or wrong {HEADER}.")
