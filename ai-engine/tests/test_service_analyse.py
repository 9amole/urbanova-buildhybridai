"""S20 Step 4: the live analyse endpoint (deadline, concurrency, cancellation, FileStore). Offline."""

import hashlib
import json
import re
import threading
import time
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
EX = ROOT / "examples" / "service"
KEY = "s" * 32
H = {"X-Service-Key": KEY}


def envelope(job="11111111-0000-4000-8000-000000000001", designs=1):
    env = json.loads((EX / "analyse.request.sample_site.json").read_text(encoding="utf-8"))
    env["request"]["designs"] = env["request"]["designs"][:designs]
    env["request"].pop("compare", None)
    env.update(job_id=job, output_prefix=f"tenants/{env['tenant_id']}/jobs/{job}")
    return env


@pytest.fixture()
def live(env, tmp_path, monkeypatch):
    """A live-mode client with a local FileStore and its own work folder (both inside tmp_path)."""
    from fastapi.testclient import TestClient

    from urbanova.service import app as app_module

    store, work = tmp_path / "store", tmp_path / "work"
    work.mkdir()
    monkeypatch.setenv("URBANOVA_FILESTORE", "local")
    monkeypatch.setenv("URBANOVA_FILESTORE_ROOT", str(store))
    monkeypatch.setenv("URBANOVA_OUTPUT_ROOT", str(work))
    monkeypatch.setattr(app_module, "POLL_S", 0.05)
    app = app_module.create_app(mode="live", keys=[KEY])
    return TestClient(app, raise_server_exceptions=False), app, store, work


RANDOM_ID = re.compile(r"^[a-z]{2,4}_[0-9a-f]{12}$")


def _sha(p: Path) -> str:
    return hashlib.sha256(p.read_bytes()).hexdigest()


def _strip(o):
    if isinstance(o, dict):
        # Timestamps differ between two runs; provider_requests[].at is to the second, so two runs straddling a second differed.
        return {k: _strip(v) for k, v in o.items() if k not in ("at", "generated_at", "calculated_at", "created_at", "estimated_at", "retrieved_at")}
    if isinstance(o, list):
        return [_strip(x) for x in o]
    if isinstance(o, str) and RANDOM_ID.match(o):
        return "<id>"  # random ids such as met_0123456789ab or hs_0123456789ab
    return o


# ------------------------------------------------------------------ the real run
def test_the_live_endpoint_gives_the_library_result_and_stores_the_files(live, tmp_path):
    from urbanova import engine

    client, _, store, work = live
    env = envelope()
    r = client.post("/internal/v2/analyse", json=env, headers=H)
    assert r.status_code == 200, r.text
    body = r.json()
    direct = engine.analyse(env["request"], tmp_path / "direct")
    assert _strip(body["result"]) == _strip(direct)  # same science as calling the library
    assert body["files"], "an analysis writes map layers"
    for f in body["files"]:
        stored = store / env["output_prefix"] / f["path"]
        assert stored.is_file() and stored.stat().st_size == f["bytes"] and _sha(stored) == f["sha256"]
    from urbanova.engine.core import MODULES

    assert body["timings"]["modules"] and set(body["timings"]["modules"]) <= set(MODULES)
    assert not any(work.iterdir()), "the work folder is removed after the call"


# ------------------------------------------------------------------ a stand-in analysis for the timing cases
@pytest.fixture()
def fake_analysis(monkeypatch):
    """engine.analyse replaced by 'modules' of `step` seconds that check the cancel token, like the real hook."""
    from urbanova import engine

    state = {"step": 0.1, "modules": 5, "ran": [], "started": threading.Event()}

    def analyse(request, out_dir, cancel=None, timings=None):
        state["started"].set()
        Path(out_dir, "00_site").mkdir(parents=True, exist_ok=True)
        Path(out_dir, "00_site", "layer.geojson").write_text("{}", encoding="utf-8")
        for i in range(state["modules"]):
            if cancel is not None:
                cancel.check()
            state["ran"].append(i)
            time.sleep(state["step"])
            if timings is not None:
                timings[f"module_{i}"] = state["step"]
        return json.loads((EX / "analyse.response.sample_site.json").read_text(encoding="utf-8"))["result"]

    monkeypatch.setattr(engine, "analyse", analyse)
    return state


def test_a_duplicate_job_gets_409_while_the_first_runs(live, fake_analysis):
    client, *_ = live
    fake_analysis["step"] = 0.3
    first = {}
    t = threading.Thread(target=lambda: first.update(r=client.post("/internal/v2/analyse", json=envelope(), headers=H)))
    t.start()
    assert fake_analysis["started"].wait(10)
    r = client.post("/internal/v2/analyse", json=envelope(), headers=H)
    t.join(20)
    assert r.status_code == 409 and r.json()["error"]["code"] == "job_running"
    assert first["r"].status_code == 200


def test_a_full_engine_answers_503_busy(live, fake_analysis, monkeypatch):
    client, app, *_ = live
    from urbanova.service import jobs

    app.state.slots = jobs.Slots(1)
    fake_analysis["step"] = 0.3
    t = threading.Thread(target=lambda: client.post("/internal/v2/analyse", json=envelope(), headers=H))
    t.start()
    assert fake_analysis["started"].wait(10)
    r = client.post("/internal/v2/analyse", json=envelope(job="11111111-0000-4000-8000-000000000002"), headers=H)
    t.join(20)
    assert r.status_code == 503 and r.json()["error"]["code"] == "busy" and r.headers["Retry-After"] == "30"
    assert app.state.slots.used == 0  # released when the run ended


def test_the_deadline_gives_504_and_cleans_up(live, fake_analysis, monkeypatch):
    client, app, store, work = live
    monkeypatch.setenv("URBANOVA_ANALYSE_DEADLINE_S", "1")
    fake_analysis.update(step=0.5, modules=20)
    r = client.post("/internal/v2/analyse", json=envelope(), headers=H)
    assert r.status_code == 504 and r.json()["error"]["code"] == "deadline" and r.json()["error"]["retryable"] is True
    for _ in range(50):  # the worker thread stops at its next "module" and frees the slot
        if app.state.slots.used == 0:
            break
        time.sleep(0.1)
    assert app.state.slots.used == 0 and len(fake_analysis["ran"]) < 20
    assert not any(work.iterdir()), "the work folder is removed"
    assert not list(store.rglob("*.geojson")), "a stopped run uploads nothing"
    assert not app.state.running.ids  # a retry of the same job is accepted


def test_a_caller_that_goes_away_stops_the_run(live, fake_analysis, monkeypatch):
    from starlette.requests import Request

    client, app, store, work = live
    fake_analysis.update(step=0.2, modules=30)

    async def gone(self):
        return True

    monkeypatch.setattr(Request, "is_disconnected", gone)
    r = client.post("/internal/v2/analyse", json=envelope(), headers=H)
    assert r.status_code == 499
    for _ in range(50):
        if app.state.slots.used == 0:
            break
        time.sleep(0.1)
    assert app.state.slots.used == 0 and len(fake_analysis["ran"]) < 30
    assert not any(work.iterdir()) and not any(store.rglob("*.geojson"))


def test_a_failed_upload_removes_what_it_put_and_the_work_folder(live, fake_analysis, tmp_path):
    from urbanova.service.filestore import FileStoreError, LocalFileStore

    client, app, store, work = live
    fake_analysis["step"] = 0.0

    class FailsOnSecond(LocalFileStore):
        calls = 0

        def put(self, key, local_path, media_type, sha256=None):
            FailsOnSecond.calls += 1
            if FailsOnSecond.calls == 2:
                raise FileStoreError("Could not write to the local FileStore: disk full")
            super().put(key, local_path, media_type, sha256)

    real_list = __import__("urbanova.service.handlers", fromlist=["list_files"]).list_files

    def two_files(out_dir):
        Path(out_dir, "00_site", "second.geojson").write_text("{}", encoding="utf-8")
        return real_list(out_dir)

    import urbanova.service.handlers as handlers

    app.state.store = FailsOnSecond(store)
    orig = handlers.list_files
    handlers.list_files = two_files
    try:
        r = client.post("/internal/v2/analyse", json=envelope(), headers=H)
    finally:
        handlers.list_files = orig
    assert r.status_code == 503 and r.json()["error"]["code"] == "not_ready" and r.json()["error"]["retryable"] is True
    assert FailsOnSecond.calls == 2, "the first file was put before the failure"
    assert not list(store.rglob("*.geojson")), "the file already put was deleted again"
    assert not any(work.iterdir()), "the work folder is removed after an error"
    assert app.state.slots.used == 0 and not app.state.running.ids


def test_an_engine_error_removes_the_work_folder(live, monkeypatch):
    from urbanova import engine

    client, app, store, work = live

    def broken(request, out_dir, cancel=None, timings=None):
        Path(out_dir, "partial.tif").write_bytes(b"x")
        raise RuntimeError("engine bug")

    monkeypatch.setattr(engine, "analyse", broken)
    r = client.post("/internal/v2/analyse", json=envelope(), headers=H)
    assert r.status_code == 500 and r.json()["error"]["code"] == "internal" and "engine bug" not in r.text
    assert not any(work.iterdir()) and not list(store.rglob("*.tif"))
    assert app.state.slots.used == 0 and not app.state.running.ids


def test_module_timings_reach_the_log_line(live, fake_analysis, caplog):
    import logging

    client, *_ = live
    fake_analysis["step"] = 0.0
    with caplog.at_level(logging.INFO, logger="urbanova.service.requests"):
        assert client.post("/internal/v2/analyse", json=envelope(), headers=H).status_code == 200
    line = [json.loads(r.getMessage()) for r in caplog.records if r.name == "urbanova.service.requests"][-1]
    assert line["job_id"] == envelope()["job_id"] and "module_timings" in line


# The engine's limit is 84° (its area calculations use UTM zones); beyond it the request is refused with a clear message.
@pytest.mark.parametrize("latitude, ok", [(84, True), (-84, True), (84.0001, False), (-84.5, False), (90, False)])
def test_latitude_boundaries(live, fake_analysis, latitude, ok):
    client, *_ = live
    fake_analysis["step"] = 0.0
    env = envelope()
    env["request"]["site"] = {"latitude": latitude, "longitude": 31.85}  # no boundary: the designs are left out below
    env["request"]["designs"] = []
    env["request"]["rules"] = {"verified": []}
    r = client.post("/internal/v2/analyse", json=env, headers=H)
    assert (r.status_code == 200) is ok, r.text


def test_a_site_only_request_with_no_designs_is_accepted(live, fake_analysis):
    client, *_ = live
    fake_analysis["step"] = 0.0
    env = envelope()
    env["request"]["designs"] = []
    for optional in ("rules", "rates", "settings", "objectives"):
        env["request"].pop(optional, None)  # missing optional fields use their defaults
    assert client.post("/internal/v2/analyse", json=env, headers=H).status_code == 200


@pytest.mark.parametrize("body", [None, {}, {"job_id": None}])
def test_empty_or_null_envelopes_are_422(live, body):
    client, app, *_ = live
    r = client.post("/internal/v2/analyse", json=body, headers=H)
    assert r.status_code == 422 and r.json()["error"]["code"] == "invalid_request" and app.state.slots.used == 0


def test_an_invalid_request_is_422_before_any_slot_is_taken(live):
    client, app, *_ = live
    bad = envelope()
    bad["request"]["site"]["latitude"] = 95
    r = client.post("/internal/v2/analyse", json=bad, headers=H)
    assert r.status_code == 422 and ["request", "site", "latitude"] in [d["loc"] for d in r.json()["error"]["details"]]
    assert app.state.slots.used == 0 and not app.state.running.ids


# ------------------------------------------------------------------ the engine hook itself
def test_the_engine_stops_at_the_next_module_boundary(env, tmp_path, monkeypatch):
    from urbanova.engine import AnalysisCancelled, analyse, core
    from urbanova.service.jobs import CancelToken

    token = CancelToken(60)
    ran = []
    real = dict(core.MODULES)

    def wrap(name):
        def run(ctx):
            ran.append(name)
            if name == "climate_baseline":
                token.cancel("client_gone")  # cancelled while this module runs: it still finishes
            return real[name](ctx)
        return run

    for name in real:
        monkeypatch.setitem(core.MODULES, name, wrap(name))
    req = {"contract_version": "2.0", "site": {"latitude": 30.12, "longitude": 31.85}, "settings": {"modules": ["climate_baseline", "vegetation", "surface_heat"]}}
    with pytest.raises(AnalysisCancelled) as e:
        analyse(req, tmp_path / "out", cancel=token)
    assert e.value.reason == "client_gone" and ran == ["climate_baseline"]


def test_analyse_without_hooks_is_unchanged(env, tmp_path):
    from urbanova.engine import analyse

    req = {"contract_version": "2.0", "site": {"latitude": 30.12, "longitude": 31.85}, "settings": {"modules": ["climate_baseline"]}}
    timings = {}
    a = analyse(req, tmp_path / "a")
    b = analyse(req, tmp_path / "b", timings=timings)
    assert _strip(a) == _strip(b) and set(timings) == {"climate_baseline"}


# ------------------------------------------------------------------ FileStore
@pytest.mark.parametrize("key", ["../etc/passwd", "/abs/key", "C:\\x", "tenants/t1/../../x", "other/t1/file", "tenants//x", "tenants/t1/./x"])
def test_bad_keys_are_refused(tmp_path, key):
    from urbanova.service.filestore import LocalFileStore

    src = tmp_path / "f.txt"
    src.write_text("x")
    with pytest.raises(ValueError):
        LocalFileStore(tmp_path / "root").put(key, src, "text/plain")


def test_local_store_put_exists_delete(tmp_path):
    from urbanova.service.filestore import LocalFileStore

    s = LocalFileStore(tmp_path / "root")
    src = tmp_path / "f.tif"
    src.write_bytes(b"data")
    s.put("tenants/t1/jobs/j1/00_site/f.tif", src, "image/tiff")
    assert s.exists("tenants/t1/jobs/j1/00_site/f.tif") and not list((tmp_path / "root").rglob("*.tmp"))
    assert s.delete_prefix("tenants/t1/jobs/j1") == 1 and not s.exists("tenants/t1/jobs/j1/00_site/f.tif")


def test_s3_store_sends_the_right_calls(tmp_path):
    import boto3
    from botocore.stub import ANY, Stubber

    from urbanova.service.filestore import S3FileStore

    client = boto3.client("s3", region_name="eu-central-1", aws_access_key_id="test", aws_secret_access_key="test")  # never sent: stubbed
    s = S3FileStore("urbanova-staging", client=client)
    src = tmp_path / "f.tif"
    src.write_bytes(b"data")
    with Stubber(client) as stub:
        stub.add_response("put_object", {}, {"Bucket": "urbanova-staging", "Key": "tenants/t1/jobs/j1/00_site/f.tif", "Body": ANY,
                                             "ContentType": "image/tiff", "Metadata": {"sha256": "abc"}})
        s.put("tenants/t1/jobs/j1/00_site/f.tif", src, "image/tiff", "abc")
        stub.add_response("list_objects_v2", {"Contents": [{"Key": "tenants/t1/jobs/j1/00_site/f.tif"}], "IsTruncated": False},
                          {"Bucket": "urbanova-staging", "Prefix": "tenants/t1/jobs/j1/"})
        stub.add_response("delete_objects", {}, {"Bucket": "urbanova-staging", "Delete": {"Objects": [{"Key": "tenants/t1/jobs/j1/00_site/f.tif"}], "Quiet": True}})
        assert s.delete_prefix("tenants/t1/jobs/j1") == 1
        stub.assert_no_pending_responses()


def test_s3_failures_become_filestore_errors(tmp_path):
    import boto3
    from botocore.stub import Stubber

    from urbanova.service.filestore import FileStoreError, S3FileStore

    client = boto3.client("s3", region_name="eu-central-1", aws_access_key_id="test", aws_secret_access_key="test")
    s = S3FileStore("b", client=client)
    src = tmp_path / "f.tif"
    src.write_bytes(b"data")
    with Stubber(client) as stub:
        stub.add_client_error("put_object", "AccessDenied", http_status_code=403)
        with pytest.raises(FileStoreError) as e:
            s.put("tenants/t1/jobs/j1/f.tif", src, "image/tiff")
    assert str(e.value).startswith("Could not write to the S3 FileStore") and "test" not in str(e.value)  # no credentials in the message


def test_filestore_readiness(monkeypatch, tmp_path):
    from urbanova.service.ready import check_filestore

    monkeypatch.setenv("URBANOVA_FILESTORE", "local")
    monkeypatch.setenv("URBANOVA_FILESTORE_ROOT", str(tmp_path / "s"))
    assert check_filestore()["status"] == "ok"
    monkeypatch.setenv("URBANOVA_FILESTORE", "s3")
    monkeypatch.delenv("URBANOVA_S3_BUCKET", raising=False)
    assert check_filestore()["status"] == "fail"
    monkeypatch.setenv("URBANOVA_FILESTORE", "floppy")
    assert check_filestore()["status"] == "fail"
