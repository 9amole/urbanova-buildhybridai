"""S20 Step 5: live extract-plan and extract-rules (same output as the library, OCR time budget, limits, errors)."""

import io
import json
import re
import secrets
import threading
import time
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
CASE = ROOT / "case_studies" / "new_cairo_nc01"
PDF = ROOT / "samples" / "sample_planning_conditions.pdf"
KEY = "x" * 32
H = {"X-Service-Key": KEY}
RANDOM_ID = re.compile(r"^[a-z]{2,4}_[0-9a-f]{12}$")  # ids such as ftr_0123456789ab differ per call

# Stand-in OCR for the time-budget test: one page takes PAGE_OCR_S, the budget is shorter, so page 1 is read and page 2 is not.
PAGE_OCR_S = 0.4
OCR_BUDGET_S = 0.3
FAKE_OCR_CONFIDENCE = 90.0  # any plausible mean word confidence; only the page text matters for the candidates
FAKE_OCR_TEXT = "Building coverage shall not exceed 35% of the net plot area. Maximum building height: 18 m."
# Stuck-extraction test: the hard deadline is short; the stand-in blocks until released (never longer than STUCK_MAX_S).
SHORT_DEADLINE_S = 0.5
STUCK_MAX_S = 10.0


def _site():
    return json.loads((ROOT / "examples" / "service" / "analyse.request.nc01.json").read_text(encoding="utf-8"))["request"]["site"]


@pytest.fixture()
def live(env, tmp_path, monkeypatch):
    from fastapi.testclient import TestClient

    from urbanova.service.app import create_app

    monkeypatch.setenv("URBANOVA_FILESTORE_ROOT", str(tmp_path / "store"))
    app = create_app(mode="live", keys=[KEY])
    return TestClient(app, raise_server_exceptions=False), app


def _rules(client, data: bytes, name="c.pdf"):
    return client.post("/internal/v2/extract-rules", files={"file": (name, io.BytesIO(data), "application/pdf")}, data={"tenant_id": "t1"}, headers=H)


def _plan(client, data: bytes, name="p.dxf", epsg="32636", site=None):
    form = {"tenant_id": "t1", "site": json.dumps(site or _site()), **({"epsg": epsg} if epsg else {})}
    return client.post("/internal/v2/extract-plan", files={"file": (name, io.BytesIO(data), "application/octet-stream")}, data=form, headers=H)


def _no_ids(o):
    """Feature ids are random per call (also inside properties); everything else must match."""
    if isinstance(o, dict):
        return {k: _no_ids(v) for k, v in o.items() if k not in ("id", "created_at")}
    if isinstance(o, list):
        return [_no_ids(x) for x in o]
    return "<id>" if isinstance(o, str) and RANDOM_ID.match(o) else o


# ------------------------------------------------------------------ same output as the library
def test_extract_rules_matches_the_library(live):
    from urbanova import engine

    client, _ = live
    r = _rules(client, PDF.read_bytes())
    assert r.status_code == 200, r.text
    body, lib = r.json(), engine.extract_rules(PDF.name, PDF.read_bytes())
    assert body["pages_not_read"] == [] and body["warnings"] == []
    assert {k: v for k, v in body.items() if k not in ("pages_not_read", "warnings")} == lib


def test_extract_plan_dxf_matches_the_library(live):
    from urbanova import engine

    client, _ = live
    dxf = (CASE / "nc01_baseline_plan.dxf").read_bytes()
    r = _plan(client, dxf)
    assert r.status_code == 200, r.text
    assert _no_ids(r.json()) == _no_ids(engine.extract_plan("p.dxf", dxf, _site(), "32636"))


def test_extract_plan_geojson_matches_the_library(live):
    from urbanova import engine

    client, _ = live
    gj = (ROOT / "samples" / "sample_plan_baseline.geojson").read_bytes()
    site = {"latitude": 30.12, "longitude": 31.85}
    r = _plan(client, gj, name="plan.geojson", epsg=None, site=site)
    assert r.status_code == 200, r.text
    assert _no_ids(r.json()) == _no_ids(engine.extract_plan("plan.geojson", gj, site))


# ------------------------------------------------------------------ OCR and its time budget
def _scanned_pdf() -> bytes:
    import sys

    sys.path.insert(0, str(ROOT / "scripts"))
    from eval_ocr import as_scan

    return as_scan(PDF.read_bytes())


def test_a_scanned_document_is_read_by_ocr(live):
    from urbanova import ocr

    ok, why = ocr.available()
    if not ok:
        pytest.skip(f"Tesseract is not installed here ({why}); the container test requires it")
    client, _ = live
    body = _rules(client, _scanned_pdf()).json()
    assert body["pages_read_by_ocr"] and body["pages_not_read"] == [] and body["candidates"]
    assert all(c["confidence"] == "low" for c in body["candidates"])


def test_a_long_scan_is_cut_at_a_page_boundary_and_says_so(live, monkeypatch):
    from urbanova import documents, ocr
    from urbanova.service import jobs

    client, _ = live
    monkeypatch.setattr(ocr, "available", lambda: (True, ""))
    calls = []

    def slow_page(path, index):
        calls.append(index)
        time.sleep(PAGE_OCR_S)
        return FAKE_OCR_TEXT, FAKE_OCR_CONFIDENCE

    monkeypatch.setattr(ocr, "read_pdf_page", slow_page)
    monkeypatch.setattr(jobs, "extract_ocr_s", lambda: OCR_BUDGET_S)
    documents._PAGES_MEMO.clear()
    r = _rules(client, _scanned_pdf())
    assert r.status_code == 200, r.text
    body = r.json()
    assert len(calls) == 1 and body["pages_not_read"] == [2]
    assert body["warnings"] and "2" in body["warnings"][0] and "not read" in body["warnings"][0]
    assert any(c["page"] == 1 for c in body["candidates"]), "what was read is still returned"
    assert not documents._PAGES_MEMO, "a cut result is not memoised"


def test_the_library_reads_every_page_without_a_limit(monkeypatch):
    from urbanova import documents, engine, ocr

    monkeypatch.setattr(ocr, "available", lambda: (True, ""))
    monkeypatch.setattr(ocr, "read_pdf_page", lambda path, i: (FAKE_OCR_TEXT, FAKE_OCR_CONFIDENCE))
    documents._PAGES_MEMO.clear()
    out = engine.extract_rules("s.pdf", _scanned_pdf())
    assert "pages_not_read" not in out and "warnings" not in out and len(out["pages_read_by_ocr"]) == 2


def test_page_ranges_are_written_compactly():
    from urbanova.engine.api import _ranges

    assert _ranges([3, 4, 5, 9]) == "3–5, 9" and _ranges([7]) == "7" and _ranges([1, 3]) == "1, 3"


# ------------------------------------------------------------------ errors and limits
def test_an_unknown_file_type_is_415(live):
    client, _ = live
    r = _rules(client, b"MZ\x90\x00", name="tool.exe")
    assert r.status_code == 415 and r.json()["error"]["code"] == "unsupported_file"


def test_an_empty_file_is_refused_with_the_error_shape(live):
    client, _ = live
    r = _rules(client, b"", name="empty.pdf")
    assert r.status_code in (415, 422) and set(r.json()["error"]) == {"code", "message", "details", "request_id", "retryable"}


def test_the_upload_size_boundary(live, monkeypatch):
    from urbanova.service import app as app_module

    client, _ = live
    monkeypatch.setattr(app_module, "MAX_UPLOAD_MB", 1.0)
    limit = 1024 * 1024
    over = _rules(client, b"%PDF-" + b"0" * (limit + 10))
    assert over.status_code == 413 and over.json()["error"]["code"] == "too_large"
    at = _rules(client, b"%PDF-" + b"0" * (limit - 5 - 400))  # at the limit (multipart overhead included): accepted, then judged as a PDF
    assert at.status_code != 413


def test_a_missing_file_or_tenant_is_422(live):
    client, _ = live
    no_file = client.post("/internal/v2/extract-rules", data={"tenant_id": "t1"}, headers=H)
    assert no_file.status_code == 422 and ["file"] in [d["loc"] for d in no_file.json()["error"]["details"]]
    no_tenant = client.post("/internal/v2/extract-rules", files={"file": ("c.pdf", io.BytesIO(PDF.read_bytes()), "application/pdf")}, headers=H)
    assert no_tenant.status_code == 422 and ["tenant_id"] in [d["loc"] for d in no_tenant.json()["error"]["details"]]


def test_a_bad_site_or_tenant_is_422(live):
    client, _ = live
    dxf = (CASE / "nc01_baseline_plan.dxf").read_bytes()
    r = client.post("/internal/v2/extract-plan", files={"file": ("p.dxf", io.BytesIO(dxf), "application/dxf")},
                    data={"tenant_id": "t1", "site": "{not json"}, headers=H)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"] == ["site"]
    r = client.post("/internal/v2/extract-rules", files={"file": ("c.pdf", io.BytesIO(PDF.read_bytes()), "application/pdf")},
                    data={"tenant_id": "no spaces allowed"}, headers=H)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"] == ["tenant_id"]


def test_a_dxf_without_its_epsg_code_is_422_at_file(live):
    client, _ = live
    r = _plan(client, (CASE / "nc01_baseline_plan.dxf").read_bytes(), epsg=None)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"][0] == "file"


def test_full_quick_call_slots_give_503(live):
    from urbanova.service import jobs

    client, app = live
    app.state.light = jobs.Slots(1)
    app.state.light.take()
    r = _rules(client, PDF.read_bytes())
    assert r.status_code == 503 and r.json()["error"]["code"] == "busy" and r.headers["Retry-After"] == "30"


def test_a_stuck_extraction_gets_504_at_once_and_frees_its_slot_later(env, monkeypatch):
    """Timing needs a real server: the test client waits for leftover threads before it returns the response."""
    import httpx
    import uvicorn

    from urbanova import engine
    from urbanova.service import jobs
    from urbanova.service.app import create_app

    key = secrets.token_urlsafe(32)
    app = create_app(mode="live", keys=[key])
    release = threading.Event()

    def stuck(name, content, max_seconds=None):
        release.wait(STUCK_MAX_S)
        return {}

    monkeypatch.setattr(engine, "extract_rules", stuck)
    monkeypatch.setattr(jobs, "extract_deadline_s", lambda: SHORT_DEADLINE_S)
    server = uvicorn.Server(uvicorn.Config(app, host="127.0.0.1", port=0, log_level="warning"))
    th = threading.Thread(target=server.run, daemon=True)
    th.start()
    try:
        while not server.started:
            time.sleep(0.05)
        port = server.servers[0].sockets[0].getsockname()[1]
        t0 = time.monotonic()
        r = httpx.post(f"http://127.0.0.1:{port}/internal/v2/extract-rules", headers={"X-Service-Key": key}, data={"tenant_id": "t1"},
                       files={"file": ("c.pdf", PDF.read_bytes(), "application/pdf")}, timeout=STUCK_MAX_S * 2)
        waited = time.monotonic() - t0
        assert r.status_code == 504 and r.json()["error"]["code"] == "deadline"
        assert waited < STUCK_MAX_S / 2, "the answer comes at the deadline, not when the stuck call ends"
        assert app.state.light.used == 1, "the slot stays taken while the stuck call still runs"
        release.set()
        for _ in range(100):
            if app.state.light.used == 0:
                break
            time.sleep(0.05)
        assert app.state.light.used == 0
    finally:
        release.set()
        server.should_exit = True
        th.join(10)


def test_no_client_data_is_kept(live, env):
    client, _ = live

    def files():
        return {p.relative_to(env.data_dir).as_posix() for p in env.data_dir.rglob("*") if p.is_file() and not p.relative_to(env.data_dir).as_posix().startswith("cache/")}

    before = files()
    assert _rules(client, PDF.read_bytes()).status_code == 200
    assert _plan(client, (CASE / "nc01_baseline_plan.dxf").read_bytes()).status_code == 200
    assert files() == before
