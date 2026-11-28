"""S20 Step 1: contract 2.0, the service OpenAPI, the examples, mock mode and `validate` for requests."""

import json
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
EX = ROOT / "examples" / "service"
KEY_A, KEY_B = "a" * 32, "b" * 40


@pytest.fixture()
def client(monkeypatch):
    from fastapi.testclient import TestClient

    from urbanova.service import mock
    from urbanova.service.app import create_app

    monkeypatch.setattr(mock, "SLOW_S", 0.0)
    return TestClient(create_app(mode="mock", keys=[KEY_A, KEY_B]))


def ex(name):
    return json.loads((EX / name).read_text(encoding="utf-8"))


K = {"X-Service-Key": KEY_A}


# ------------------------------------------------------------------ contract and generated files
def test_service_openapi_file_is_current():
    from urbanova.service.openapi import openapi_document

    saved = json.loads((ROOT / "schemas" / "service_openapi.json").read_text(encoding="utf-8"))
    assert saved == json.loads(json.dumps(openapi_document())), "regenerate with: python -m urbanova.engine schema --out schemas"


def test_contract_is_2_0_and_old_requests_are_still_accepted():
    from urbanova.engine import CONTRACT_VERSION, validate_request

    req = ex("analyse.request.sample_site.json")["request"]
    assert CONTRACT_VERSION == "2.0"
    for v in ("1.3", "2.0", "1.0"):
        assert validate_request({**req, "contract_version": v})["valid"]


def test_the_search_report_is_optional():
    from urbanova.engine.contract import Recommendation

    rec = dict(ex("analyse.response.sample_site.json")["result"]["designs"][0]["recommendations"][0])
    rec.pop("search", None)  # a 1.x result has no search field at all
    assert Recommendation.model_validate(rec).search is None
    with_search = {**rec, "search": {"method": "grid_greedy", "grid_step_requested_m": 4, "grid_step_used_m": 6.3, "candidates_evaluated": 1500,
                                     "max_candidates": 1500, "mode": "capped"}}
    assert Recommendation.model_validate(with_search).search.mode == "capped"


MODELS = {
    "analyse.request.": "AnalyseRequest", "analyse.response.": "AnalyseResponse", "extract_plan.response": "ExtractPlanResponse",
    "extract_rules.response": "ExtractRulesResponse", "ai_insights.request": "InsightsRequest", "ai_ask.request": "AskRequest",
    "ai_chat.request": "ChatRequest", "ai_insights.response": "AiAnswer", "ai_ask.response": "AiAnswer", "ai_chat.response": "AiAnswer",
    "ai_what_if.parse.request": "WhatIfParseRequest", "ai_what_if.parse.response": "WhatIfParseResponse",
    "ai_what_if.apply.request": "WhatIfApplyRequest", "ai_what_if.apply.response": "WhatIfApplyResponse",
    "report.request": "ReportRequest", "report.response": "ReportResponse", "health": "HealthResponse", "ready": "ReadyResponse",
}


@pytest.mark.parametrize("path", sorted(EX.glob("*.json")), ids=lambda p: p.name)
def test_every_example_matches_its_model(path):
    from urbanova.engine.contract import ErrorBody
    from urbanova.service import models

    name, data = path.name, json.loads(path.read_text(encoding="utf-8"))
    if name.startswith("error."):
        ErrorBody.model_validate(data)
        return
    if name == "analyse.request.invalid.json" or name.endswith(".request.json") and name.startswith("extract_"):
        return  # an invalid request on purpose / a description of multipart fields
    model = next((m for prefix, m in MODELS.items() if name.startswith(prefix)), None)
    assert model, f"no model for example {name}"
    getattr(models, model).model_validate(data)


def test_example_errors_carry_their_codes():
    for name, code in (("error.401.json", "unauthorised"), ("error.413.json", "too_large"), ("error.415.json", "unsupported_file"),
                       ("error.422.json", "invalid_request"), ("error.503.json", "busy"), ("error.504.json", "deadline")):
        assert ex(name)["error"]["code"] == code, name


# ------------------------------------------------------------------ mock mode
def test_health_needs_no_key_and_says_little(client):
    r = client.get("/internal/health")
    assert r.status_code == 200 and set(r.json()) == {"status", "engine_version", "contract_version", "mode"}


def test_keys_are_checked_and_both_rotation_keys_work(client):
    req = ex("analyse.request.sample_site.json")
    assert client.post("/internal/v2/analyse", json=req).status_code == 401
    assert client.post("/internal/v2/analyse", json=req, headers={"X-Service-Key": "x" * 32}).json()["error"]["code"] == "unauthorised"
    for key in (KEY_A, KEY_B):
        r = client.post("/internal/v2/analyse", json=req, headers={"X-Service-Key": key})
        assert r.status_code == 200 and r.json()["job_id"] == req["job_id"]


def test_short_or_missing_keys_stop_the_service():
    from urbanova.service.auth import KeyConfigError, load_keys

    for raw in ("", "short", "a" * 32 + "," + "b" * 32 + "," + "c" * 32):
        with pytest.raises(KeyConfigError) as e:
            load_keys(raw)
        assert "short" not in str(e.value) and "aaaa" not in str(e.value)  # the key text is never echoed


def test_an_invalid_request_gets_the_same_locations_as_the_cli(client, tmp_path):
    bad = ex("analyse.request.invalid.json")
    r = client.post("/internal/v2/analyse", json=bad, headers=K)
    assert r.status_code == 422 and r.json()["error"]["code"] == "invalid_request"
    locs = [d["loc"] for d in r.json()["error"]["details"]]
    f = tmp_path / "bad.json"
    f.write_text(json.dumps(bad["request"]), encoding="utf-8")
    cli = subprocess.run([sys.executable, "-m", "urbanova.engine", "validate", str(f)], capture_output=True, text=True, cwd=ROOT)
    assert cli.returncode == 2
    assert [["request", *e["loc"]] for e in json.loads(cli.stdout)["errors"]] == locs


def test_deeper_engine_checks_run_in_mock_mode(client):
    req = ex("analyse.request.sample_site.json")
    req["request"]["designs"][0]["features"]["features"][0]["properties"]["feature_type"] = "spaceship"
    r = client.post("/internal/v2/analyse", json=req, headers=K)
    assert r.status_code == 422 and r.json()["error"]["details"][0]["loc"][:3] == ["request", "designs", 0]


def test_output_prefix_must_match_tenant_and_job(client):
    req = ex("analyse.request.sample_site.json")
    req["output_prefix"] = "tenants/other/jobs/" + req["job_id"]
    assert client.post("/internal/v2/analyse", json=req, headers=K).status_code == 422


@pytest.mark.parametrize("scenario, status", [("error_422", 422), ("error_503", 503), ("error_504", 504), ("slow", 200)])
def test_mock_scenarios(client, scenario, status):
    r = client.post("/internal/v2/analyse", json=ex("analyse.request.sample_site.json"), headers={**K, "X-Mock-Scenario": scenario})
    assert r.status_code == status
    if status == 503:
        assert r.headers["Retry-After"] == "30" and r.json()["error"]["retryable"] is True
    if status != 200:
        assert set(r.json()["error"]) == {"code", "message", "details", "request_id", "retryable"}


def test_every_route_returns_its_example(client):
    import io

    assert client.post("/internal/v2/analyse", json=ex("analyse.request.nc01.json"), headers=K).json()["result"]["request_id"] == "example-nc01"
    for route, name in (("ai/insights", "ai_insights"), ("ai/ask", "ai_ask"), ("ai/chat", "ai_chat")):
        r = client.post(f"/internal/v2/{route}", json=ex(f"{name}.request.json"), headers=K)
        assert r.status_code == 200 and r.json() == ex(f"{name}.response.json"), route
    r = client.post("/internal/v2/ai/chat", json=ex("ai_chat.request.other_site.json"), headers=K)
    assert r.json()["refusal"] == "other_site"
    for mode in ("parse", "apply"):
        r = client.post("/internal/v2/ai/what-if", json=ex(f"ai_what_if.{mode}.request.json"), headers=K)
        assert r.status_code == 200 and r.json() == ex(f"ai_what_if.{mode}.response.json"), mode
    r = client.post("/internal/v2/report", json=ex("report.request.ar.json"), headers=K)
    assert {"report_ar.pdf", "report_ar.html"} <= {f["path"] for f in r.json()["files"]}
    pdf = (ROOT / "samples" / "sample_planning_conditions.pdf").read_bytes()
    r = client.post("/internal/v2/extract-rules", files={"file": ("c.pdf", io.BytesIO(pdf), "application/pdf")}, data={"tenant_id": "t1"}, headers=K)
    assert r.status_code == 200 and r.json()["candidates"]
    dxf = (ROOT / "case_studies" / "new_cairo_nc01" / "nc01_baseline_plan.dxf").read_bytes()
    site = json.dumps(ex("analyse.request.nc01.json")["request"]["site"])
    r = client.post("/internal/v2/extract-plan", files={"file": ("p.dxf", io.BytesIO(dxf), "application/dxf")},
                    data={"tenant_id": "t1", "site": site, "epsg": "32636"}, headers=K)
    assert r.status_code == 200 and r.json()["features"]["type"] == "FeatureCollection"
    assert client.get("/internal/ready", headers=K).json()["checks"]


def test_unsupported_files_get_415(client):
    import io

    r = client.post("/internal/v2/extract-rules", files={"file": ("x.exe", io.BytesIO(b"MZ"), "application/octet-stream")}, data={"tenant_id": "t1"}, headers=K)
    assert r.status_code == 415 and r.json()["error"]["code"] == "unsupported_file"


def test_request_id_is_echoed(client):
    r = client.get("/internal/health", headers={"X-Request-Id": "job-42.attempt-1"})
    assert r.headers["X-Request-Id"] == "job-42.attempt-1"
    assert client.get("/internal/health", headers={"X-Request-Id": "bad id with spaces"}).headers["X-Request-Id"] != "bad id with spaces"


def test_no_live_route_says_not_implemented_any_more():
    """Since S20 Step 6 every route runs in live mode; 501 stays in the error table only for future routes."""
    import inspect

    from urbanova.service import app as app_module

    assert 'not_yet("' not in inspect.getsource(app_module)


# ------------------------------------------------------------------ validate from the command line
def test_validate_detects_requests_and_results(tmp_path):
    def run(obj, *extra):
        f = tmp_path / "f.json"
        f.write_text(json.dumps(obj), encoding="utf-8")
        return subprocess.run([sys.executable, "-m", "urbanova.engine", "validate", str(f), *extra], capture_output=True, text=True, cwd=ROOT)

    ok = run(ex("analyse.request.sample_site.json")["request"])
    assert ok.returncode == 0 and json.loads(ok.stdout)["valid"] is True
    res = run(ex("analyse.response.sample_site.json")["result"])
    assert res.returncode == 0 and res.stdout.strip() == "valid"
    assert run(ex("analyse.request.sample_site.json")["request"], "--kind", "result").returncode == 2
