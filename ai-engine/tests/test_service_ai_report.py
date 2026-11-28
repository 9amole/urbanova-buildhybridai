"""S20 Step 6: live AI routes and the report route (offline, no real AI provider)."""

import hashlib
import json
import re
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
EX = ROOT / "examples" / "service"
KEY = "r" * 32
H = {"X-Service-Key": KEY}
RANDOM_ID = re.compile(r"^[a-z]{2,4}_[0-9a-f]{12}$")  # ids made per call, e.g. fea_0123456789ab
SHORT_DEADLINE_S = 0.5  # the quick-call deadline in the stuck-call test
STUCK_MAX_S = 10.0  # the stuck stand-in never blocks longer than this
FAKE_KEY = "test-key-not-real"  # a fake provider key: the provider endpoint is patched, nothing is sent


def ex(name):
    return json.loads((EX / name).read_text(encoding="utf-8"))


def no_ids(o):
    if isinstance(o, dict):
        return {k: no_ids(v) for k, v in o.items()}
    if isinstance(o, list):
        return [no_ids(x) for x in o]
    if isinstance(o, float):
        return round(o, 9)  # Linux and Windows maths libraries differ in the last digit (~1e-15 degrees); 1e-9 is ~0.1 mm
    return "<id>" if isinstance(o, str) and RANDOM_ID.match(o) else o


@pytest.fixture()
def live(env, tmp_path, monkeypatch):
    from fastapi.testclient import TestClient

    from urbanova.service.app import create_app

    monkeypatch.setenv("URBANOVA_FILESTORE_ROOT", str(tmp_path / "store"))
    monkeypatch.setenv("URBANOVA_OUTPUT_ROOT", str(tmp_path / "work"))
    (tmp_path / "work").mkdir()
    return TestClient(create_app(mode="live", keys=[KEY]), raise_server_exceptions=False), tmp_path


@pytest.mark.parametrize("route, name", [("ai/insights", "ai_insights"), ("ai/ask", "ai_ask"), ("ai/chat", "ai_chat"),
                                         ("ai/what-if", "ai_what_if.parse"), ("ai/what-if", "ai_what_if.apply")])
def test_live_ai_answers_equal_the_mock_examples(live, route, name):
    client, _ = live
    r = client.post(f"/internal/v2/{route}", json=ex(f"{name}.request.json"), headers=H)
    assert r.status_code == 200, r.text
    assert no_ids(r.json()) == no_ids(ex(f"{name}.response.json"))


def test_chat_refuses_another_site_without_a_model(live):
    client, _ = live
    r = client.post("/internal/v2/ai/chat", json=ex("ai_chat.request.other_site.json"), headers=H)
    assert r.json()["refusal"] == "other_site" and r.json()["generated_by"] == "rule"


def test_an_unknown_design_is_422(live):
    client, _ = live
    r = client.post("/internal/v2/ai/ask", json={**ex("ai_ask.request.json"), "design_id": "nope"}, headers=H)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"] == ["design_id"]


@pytest.mark.parametrize("lang", ["en", "ar"])
def test_reports_are_built_and_stored(live, lang):
    client, tmp = live
    req = ex(f"report.request.{lang}.json")
    r = client.post("/internal/v2/report", json=req, headers=H)
    assert r.status_code == 200, r.text
    files = {f["path"]: f for f in r.json()["files"]}
    suffix = "_ar" if lang == "ar" else ""
    assert {f"report{suffix}.pdf", f"report{suffix}.html"} <= set(files)
    for path, f in files.items():
        stored = tmp / "store" / req["output_prefix"] / path
        assert hashlib.sha256(stored.read_bytes()).hexdigest() == f["sha256"]
    pdf = (tmp / "store" / req["output_prefix"] / f"report{suffix}.pdf").read_bytes()
    assert pdf[:5] == b"%PDF-"
    if lang == "ar":
        html = (tmp / "store" / req["output_prefix"] / "report_ar.html").read_text(encoding="utf-8")
        assert b"NotoNaskh" in pdf and re.search(r"<div dir='rtl' lang='ar' class='ar'>", html)
    assert not any((tmp / "work").iterdir()), "the work folder is removed"


# ------------------------------------------------------------------ a fake AI provider (no network)
def _fake_provider(monkeypatch, env, content: str):
    import httpx

    from urbanova.ai import llm

    monkeypatch.setattr(env, "offline", False)
    monkeypatch.setenv("URBANOVA_LLM_GROQ_API_KEY", FAKE_KEY)
    monkeypatch.setenv("URBANOVA_LLM_PROVIDERS", "groq")
    monkeypatch.setenv("URBANOVA_LLM_GROQ_MODELS", "openai/gpt-oss-120b")

    def post(url, json=None, headers=None, timeout=None):
        return httpx.Response(200, json={"choices": [{"message": {"content": content}}], "usage": {"prompt_tokens": 1, "completion_tokens": 1}},
                              request=httpx.Request("POST", url))

    monkeypatch.setattr(llm.httpx, "post", post)


def _hotspot_1(result):
    d = next(x for x in result["designs"] if x["design_id"] == "baseline")
    return next(h for h in d["hotspots"] if h["number"] == 1)


def test_a_checked_model_answer_is_returned_as_ai(live, env, monkeypatch):
    client, _ = live
    req = {**ex("ai_ask.request.json"), "question": "How large is hotspot 1?", "ai_allowed": True}
    h1 = _hotspot_1(req["result"])
    good = {"answer": [{"text": f"Hotspot 1 covers {h1['area_m2']:g} m².", "claim_type": "metric_value", "evidence_ids": [h1["id"]]}]}
    _fake_provider(monkeypatch, env, json.dumps(good))
    r = client.post("/internal/v2/ai/ask", json=req, headers=H)
    assert r.status_code == 200 and r.json()["generated_by"] == "ai", r.text


def test_an_invented_number_falls_back_with_ai_failed(live, env, monkeypatch):
    client, _ = live
    req = {**ex("ai_ask.request.json"), "question": "How large is hotspot 1?", "ai_allowed": True}
    h1 = _hotspot_1(req["result"])
    bad = {"answer": [{"text": "Hotspot 1 covers 98,765 m².", "claim_type": "metric_value", "evidence_ids": [h1["id"]]}]}
    _fake_provider(monkeypatch, env, json.dumps(bad))
    body = client.post("/internal/v2/ai/ask", json=req, headers=H).json()
    assert body["generated_by"] == "fallback" and body["fallback_reason"] == "ai_failed" and "98,765" not in json.dumps(body)


def test_no_configured_provider_falls_back_with_ai_quota(live, env, monkeypatch):
    client, _ = live
    monkeypatch.setattr(env, "offline", False)
    monkeypatch.setenv("URBANOVA_LLM_PROVIDERS", "groq")
    monkeypatch.delenv("URBANOVA_LLM_GROQ_API_KEY", raising=False)
    body = client.post("/internal/v2/ai/ask", json={**ex("ai_ask.request.json"), "ai_allowed": True}, headers=H).json()
    assert body["generated_by"] == "fallback" and body["fallback_reason"] == "ai_quota"


def test_ask_refuses_a_prediction_without_a_model(live):
    client, _ = live
    body = client.post("/internal/v2/ai/ask", json={**ex("ai_ask.request.json"), "question": "How many degrees cooler will hotspot 1 be with trees?"},
                       headers=H).json()
    assert body["generated_by"] == "rule" and body["refusal"] == "prediction"


# ------------------------------------------------------------------ errors and limits
def test_what_if_apply_without_a_boundary_is_422(live):
    client, _ = live
    req = ex("ai_what_if.apply.request.json")
    req["site"] = {"latitude": req["site"]["latitude"], "longitude": req["site"]["longitude"]}
    r = client.post("/internal/v2/ai/what-if", json=req, headers=H)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"] == ["site"]


def test_full_quick_call_slots_give_503(live):
    from urbanova.service import jobs

    client, _ = live
    app = client.app
    app.state.light = jobs.Slots(1)
    app.state.light.take()
    r = client.post("/internal/v2/ai/ask", json=ex("ai_ask.request.json"), headers=H)
    assert r.status_code == 503 and r.json()["error"]["code"] == "busy"


def test_a_stuck_ai_call_gets_504_at_once(env, monkeypatch):
    """Timing needs a real server: the test client waits for leftover threads."""
    import secrets
    import threading
    import time

    import httpx
    import uvicorn

    from urbanova.service import handlers, jobs
    from urbanova.service.app import create_app

    key = secrets.token_urlsafe(32)
    app = create_app(mode="live", keys=[key])
    release = threading.Event()

    def stuck(env_):
        release.wait(STUCK_MAX_S)
        return {}

    monkeypatch.setattr(handlers, "_ask", stuck)
    monkeypatch.setattr(jobs, "extract_deadline_s", lambda: SHORT_DEADLINE_S)
    server = uvicorn.Server(uvicorn.Config(app, host="127.0.0.1", port=0, log_level="warning"))
    th = threading.Thread(target=server.run, daemon=True)
    th.start()
    try:
        while not server.started:
            time.sleep(0.05)
        port = server.servers[0].sockets[0].getsockname()[1]
        t0 = time.monotonic()
        r = httpx.post(f"http://127.0.0.1:{port}/internal/v2/ai/ask", json=ex("ai_ask.request.json"), headers={"X-Service-Key": key},
                       timeout=STUCK_MAX_S * 2)
        assert r.status_code == 504 and time.monotonic() - t0 < STUCK_MAX_S / 2
    finally:
        release.set()
        server.should_exit = True
        th.join(10)


# ------------------------------------------------------------------ report details and no client data kept
def test_an_unusable_work_folder_gives_a_retryable_503(live, monkeypatch):
    import tempfile as tempfile_module

    client, _ = live

    def no_space(*args, **kwargs):
        raise OSError(28, "No space left on device")

    monkeypatch.setattr(tempfile_module, "mkdtemp", no_space)
    r = client.post("/internal/v2/report", json=ex("report.request.en.json"), headers=H)
    assert r.status_code == 503 and r.json()["error"]["code"] == "not_ready" and r.json()["error"]["retryable"] is True


def test_a_report_without_a_design_still_builds(live):
    client, _ = live
    req = ex("report.request.en.json")
    req["request"] = {**req["request"], "designs": [], "compare": None}
    req["request"].pop("compare")
    r = client.post("/internal/v2/report", json=req, headers=H)
    assert r.status_code == 200 and "report.pdf" in {f["path"] for f in r.json()["files"]}


def test_no_client_data_is_kept(live, env):
    client, _ = live

    def files():
        return {p.relative_to(env.data_dir).as_posix() for p in env.data_dir.rglob("*")
                if p.is_file() and not p.relative_to(env.data_dir).as_posix().startswith(("cache/", "store/"))}  # the FileStore holds the outputs on purpose

    before = files()
    for route, name in (("ai/insights", "ai_insights"), ("ai/chat", "ai_chat")):
        assert client.post(f"/internal/v2/{route}", json=ex(f"{name}.request.json"), headers=H).status_code == 200
    assert client.post("/internal/v2/report", json=ex("report.request.ar.json"), headers=H).status_code == 200
    assert files() == before
