"""S20 Step 3: service authentication and startup refusal."""

import json
import logging

import pytest

KEY_A, KEY_B = "a" * 32, "b" * 48


@pytest.fixture()
def client():
    from fastapi.testclient import TestClient

    from urbanova.service.app import create_app

    return TestClient(create_app(mode="live", keys=[KEY_A, KEY_B]))


def test_ready_needs_a_valid_key(client):
    assert client.get("/internal/ready").status_code == 401
    assert client.get("/internal/ready", headers={"X-Service-Key": "z" * 32}).status_code == 401
    assert client.get("/internal/ready", headers={"X-Service-Key": KEY_A[:-1]}).status_code == 401
    for key in (KEY_A, KEY_B):  # both keys work during a rotation
        assert client.get("/internal/ready", headers={"X-Service-Key": key}).status_code in (200, 503)


def test_health_needs_no_key_and_tells_nothing_else(client):
    r = client.get("/internal/health")
    assert r.status_code == 200 and set(r.json()) == {"status", "engine_version", "contract_version", "mode"}


@pytest.mark.parametrize("keys", ["", "too-short", ",".join(["k" * 32] * 3)])
def test_the_service_refuses_to_start_without_valid_keys(monkeypatch, capsys, keys):
    from urbanova.service.__main__ import main

    monkeypatch.setenv("URBANOVA_SERVICE_KEYS", keys)
    assert main() == 2
    err = capsys.readouterr().err
    assert "not started" in err and "too-short" not in err and "kkkk" not in err  # the key text is never echoed


def test_an_unknown_mode_is_refused(monkeypatch, capsys):
    from urbanova.service.__main__ import main

    monkeypatch.setenv("URBANOVA_SERVICE_KEYS", KEY_A)
    monkeypatch.setenv("URBANOVA_SERVICE_MODE", "production-ish")
    assert main() == 2 and "URBANOVA_SERVICE_MODE" in capsys.readouterr().err


def test_keys_never_reach_the_log(client, caplog):
    with caplog.at_level(logging.INFO, logger="urbanova.service"):
        client.get("/internal/ready", headers={"X-Service-Key": KEY_A})
        client.get("/internal/ready", headers={"X-Service-Key": "wrong-key-" + "w" * 30})
    text = caplog.text
    assert KEY_A not in text and "wrong-key-" not in text
    lines = [json.loads(r.getMessage()) for r in caplog.records if r.name == "urbanova.service.requests"]
    assert [x["status"] for x in lines][-1] == 401
