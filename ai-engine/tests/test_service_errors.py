"""S20 Step 3: every error uses the one error shape, and each request is logged once as JSON without its content."""

import io
import json
import logging

import pytest

KEY = "e" * 32
H = {"X-Service-Key": KEY}
FIELDS = {"code", "message", "details", "request_id", "retryable"}


@pytest.fixture()
def app():
    from urbanova.service.app import create_app

    return create_app(mode="mock", keys=[KEY])


@pytest.fixture()
def client(app):
    from fastapi.testclient import TestClient

    return TestClient(app, raise_server_exceptions=False)


def _err(r, status, code, retryable=False):
    assert r.status_code == status, r.text
    body = r.json()["error"]
    assert set(body) == FIELDS and body["code"] == code and body["retryable"] is retryable and body["request_id"]
    return body


def test_broken_json_is_400(client):
    _err(client.post("/internal/v2/ai/ask", content=b"{not json", headers={**H, "Content-Type": "application/json"}), 400, "bad_json")


def test_unknown_route_is_404(client):
    _err(client.get("/internal/v2/nothing-here", headers=H), 404, "not_found")


def test_missing_key_is_401(client):
    _err(client.post("/internal/v2/ai/ask", json={}), 401, "unauthorised")


def test_too_large_is_413(client):
    _err(client.post("/internal/v2/ai/ask", content=b"{}", headers={**H, "Content-Type": "application/json", "Content-Length": str(11 * 1024 * 1024)}),
         413, "too_large")


def test_the_size_limit_boundary(client):
    from urbanova.service import app as app_module

    limit = int(app_module.MAX_JSON_MB * 1024 * 1024)
    at = client.post("/internal/v2/ai/ask", content=b"{}", headers={**H, "Content-Type": "application/json", "Content-Length": str(limit)})
    assert at.status_code != 413  # exactly at the limit is allowed (it then fails validation, 4xx other than 413)
    _err(client.post("/internal/v2/ai/ask", content=b"{}", headers={**H, "Content-Type": "application/json", "Content-Length": str(limit + 1)}),
         413, "too_large")


def test_an_empty_or_null_body_is_a_clean_error(client):
    r = client.post("/internal/v2/ai/ask", content=b"", headers={**H, "Content-Type": "application/json"})
    assert r.status_code in (400, 422) and set(r.json()["error"]) == FIELDS
    _err(client.post("/internal/v2/ai/ask", content=b"null", headers={**H, "Content-Type": "application/json"}), 422, "invalid_request")


def test_unsupported_file_is_415(client):
    _err(client.post("/internal/v2/extract-rules", files={"file": ("x.exe", io.BytesIO(b"MZ"), "application/octet-stream")}, data={"tenant_id": "t1"},
                     headers=H), 415, "unsupported_file")


def test_invalid_request_is_422_with_locations(client):
    body = _err(client.post("/internal/v2/ai/ask", json={"tenant_id": "bad tenant!", "question": ""}, headers=H), 422, "invalid_request")
    locs = [d["loc"] for d in body["details"]]
    assert ["tenant_id"] in locs and ["question"] in locs and ["result"] in locs


def test_unexpected_errors_are_500_with_a_generic_message(app, client, caplog):
    @app.get("/internal/v2/boom")
    def boom():
        raise RuntimeError("secret detail that must stay in the log")

    with caplog.at_level(logging.ERROR, logger="urbanova.service"):
        body = _err(client.get("/internal/v2/boom", headers=H), 500, "internal")
    assert "secret detail" not in json.dumps(body) and "secret detail" in caplog.text


def test_a_failing_dependency_makes_ready_503(monkeypatch):
    from fastapi.testclient import TestClient

    from urbanova.service import ready
    from urbanova.service.app import create_app

    monkeypatch.setitem(ready.CHECKS, "output_dir", lambda: {"status": "fail", "reason": "not writable"})
    r = TestClient(create_app(mode="live", keys=[KEY])).get("/internal/ready", headers=H)
    body = _err(r, 503, "not_ready", retryable=True)
    assert r.headers["Retry-After"] == "30" and body["details"] == [{"loc": ["checks", "output_dir"], "msg": "not writable"}]


def test_one_json_log_line_per_request_without_content(client, caplog):
    sentinel = "PRIVATE-QUESTION-TEXT-42"
    ex = json.loads(open("examples/service/ai_ask.request.json", encoding="utf-8").read())
    with caplog.at_level(logging.INFO, logger="urbanova.service.requests"):
        r = client.post("/internal/v2/ai/ask", json={**ex, "question": sentinel}, headers={**H, "X-Request-Id": "req-7"})
    assert r.status_code == 200
    lines = [json.loads(x.getMessage()) for x in caplog.records if x.name == "urbanova.service.requests"]
    assert len(lines) == 1
    line = lines[0]
    assert line["request_id"] == "req-7" and line["route"] == "/internal/v2/ai/ask" and line["status"] == 200
    assert line["tenant_id"] == ex["tenant_id"] and isinstance(line["duration_ms"], int)
    assert sentinel not in caplog.text and "Which hotspot" not in caplog.text
