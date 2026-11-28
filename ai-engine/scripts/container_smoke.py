"""Smoke test of a running engine service (the container in CI, or a local service).

    URBANOVA_SMOKE_KEY=<the service key> python scripts/container_smoke.py --url http://127.0.0.1:8080

The service must run in live mode with URBANOVA_OFFLINE=1 (no outside data needed). Checks: health; readiness with
Tesseract ok; an offline analysis of the sample site with its files; OCR of an image-only copy of the sample planning
PDF; the English and Arabic reports; a wrong key is refused. Exit code 0 when everything passes. The key is never printed.
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[1]
EX = ROOT / "examples" / "service"
WAIT_FOR_HEALTH_S = 90  # the container imports the scientific stack on start
ANALYSE_TIMEOUT_S = 900


def _example(name: str) -> dict:
    return json.loads((EX / name).read_text(encoding="utf-8"))


def _scanned_pdf() -> bytes:
    sys.path.insert(0, str(ROOT / "scripts"))
    from eval_ocr import as_scan

    return as_scan((ROOT / "samples" / "sample_planning_conditions.pdf").read_bytes())


def run(url: str, key: str) -> list[tuple[str, bool, str]]:
    h, out = {"X-Service-Key": key}, []

    def check(name: str, ok: bool, detail: str = "") -> None:
        out.append((name, bool(ok), detail))

    deadline = time.monotonic() + WAIT_FOR_HEALTH_S
    while True:
        try:
            r = httpx.get(f"{url}/internal/health", timeout=5)
            if r.status_code == 200:
                break
        except httpx.HTTPError:
            pass
        if time.monotonic() > deadline:
            check("health", False, f"no answer within {WAIT_FOR_HEALTH_S} s")
            return out
        time.sleep(1)
    try:
        check("health", r.json().get("status") == "ok", json.dumps(r.json()))
    except ValueError:
        check("health", False, "answer is not JSON")

    def guarded(name: str, fn) -> None:
        """Run one check; a network error, timeout or a non-JSON answer is a FAIL, not a crash."""
        try:
            fn()
        except (httpx.HTTPError, ValueError, KeyError, OSError) as exc:
            check(name, False, f"{type(exc).__name__}: {str(exc)[:200]}")

    def ready() -> None:
        r = httpx.get(f"{url}/internal/ready", headers=h, timeout=30)
        tess = (r.json().get("checks") or {}).get("tesseract", {}) if r.status_code == 200 else {}
        check("ready (Tesseract ok)", r.status_code == 200 and tess.get("status") == "ok", f"{r.status_code} {tess}")

    def analyse() -> None:
        env = _example("analyse.request.sample_site.json")
        env["request"]["designs"] = env["request"]["designs"][:1]
        env["request"].pop("compare", None)
        r = httpx.post(f"{url}/internal/v2/analyse", json=env, headers=h, timeout=ANALYSE_TIMEOUT_S)
        files = r.json().get("files", []) if r.status_code == 200 else []
        check("analyse (offline) with files", r.status_code == 200 and files and all(len(f["sha256"]) == 64 for f in files),
              f"{r.status_code}, {len(files)} files")

    def ocr() -> None:
        r = httpx.post(f"{url}/internal/v2/extract-rules", headers=h, data={"tenant_id": "smoke"},
                       files={"file": ("scan.pdf", _scanned_pdf(), "application/pdf")}, timeout=120)
        body = r.json() if r.status_code == 200 else {}
        check("extract-rules reads a scan by OCR", r.status_code == 200 and body.get("pages_read_by_ocr") and body.get("candidates"),
              f"{r.status_code}, pages by OCR {len(body.get('pages_read_by_ocr') or [])}, candidates {len(body.get('candidates') or [])}")

    def report(lang: str) -> None:
        r = httpx.post(f"{url}/internal/v2/report", json=_example(f"report.request.{lang}.json"), headers=h, timeout=120)
        paths = {f["path"] for f in r.json().get("files", [])} if r.status_code == 200 else set()
        want = "report.pdf" if lang == "en" else "report_ar.pdf"
        check(f"report ({lang})", r.status_code == 200 and want in paths, f"{r.status_code}, {sorted(paths)[:4]}")

    def wrong_key() -> None:
        r = httpx.get(f"{url}/internal/ready", headers={"X-Service-Key": "wrong-" + "x" * 32}, timeout=10)
        check("wrong key refused", r.status_code == 401, str(r.status_code))

    guarded("ready (Tesseract ok)", ready)
    guarded("analyse (offline) with files", analyse)
    guarded("extract-rules reads a scan by OCR", ocr)
    for lang in ("en", "ar"):
        guarded(f"report ({lang})", lambda lang=lang: report(lang))
    guarded("wrong key refused", wrong_key)
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--url", default="http://127.0.0.1:8080")
    args = ap.parse_args()
    key = os.environ.get("URBANOVA_SMOKE_KEY", "")
    if len(key) < 32:
        print("set URBANOVA_SMOKE_KEY to the service key (32+ characters)", file=sys.stderr)
        return 2
    results = run(args.url.rstrip("/"), key)
    for name, ok, detail in results:
        print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}")
    failed = [n for n, ok, _ in results if not ok]
    print(f"smoke test: {len(results) - len(failed)}/{len(results)} passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
