"""python -m urbanova.service — run the engine service (default 0.0.0.0:8080, one process).

Startup refuses (exit code 2) when the keys are missing or invalid (URBANOVA_SERVICE_KEYS), the mode is unknown
(URBANOVA_SERVICE_MODE) or the configuration is broken; the message never contains key text. The readiness result is
logged at startup. On shutdown, running requests may finish for URBANOVA_SHUTDOWN_GRACE_S seconds (default 120);
anything still running is then stopped, and the backend worker's lease retries that job (ADR-003).
"""

from __future__ import annotations

import json
import logging
import os
import sys


def _int_env(name: str, default: int) -> int:
    try:
        return int(os.environ.get(name, str(default)))
    except ValueError:
        return default


def main() -> int:
    level = os.environ.get("URBANOVA_LOG_LEVEL", "info").upper()
    logging.basicConfig(level=getattr(logging, level, logging.INFO), format="%(message)s", stream=sys.stdout, force=True)
    log = logging.getLogger("urbanova.service")

    from .app import create_app
    from .auth import KeyConfigError
    from .ready import readiness

    try:
        app = create_app()
    except (KeyConfigError, ValueError) as exc:
        print(f"urbanova.service: not started: {exc}", file=sys.stderr)
        return 2
    ready = readiness()
    log.info(json.dumps({"event": "startup", "mode": app.state.mode, "readiness": ready["status"],
                         "checks": {k: c["status"] for k, c in ready["checks"].items()}}))
    if ready["checks"]["config"]["status"] == "fail":
        print(f"urbanova.service: not started: {ready['checks']['config']['reason']}", file=sys.stderr)
        return 2
    for name, c in ready["checks"].items():
        if c["status"] != "ok":
            log.warning(json.dumps({"event": "startup_check", "check": name, "status": c["status"], "reason": c["reason"]}))

    import uvicorn

    uvicorn.run(app, host=os.environ.get("URBANOVA_SERVICE_HOST", "0.0.0.0"), port=_int_env("URBANOVA_SERVICE_PORT", 8080),
                proxy_headers=False, workers=1, access_log=False, log_level=level.lower() if level.lower() in ("debug", "info", "warning", "error") else "info",
                timeout_graceful_shutdown=_int_env("URBANOVA_SHUTDOWN_GRACE_S", 120))
    return 0


if __name__ == "__main__":
    sys.exit(main())
