"""S20 Step 2: the optimiser reports its search, caches are per tenant / expiring / atomic, nothing about a client is kept,
and the shape model is checked before it is loaded."""

import json
import os
import time
from pathlib import Path

import httpx
import pytest
from shapely.geometry import box

ROOT = Path(__file__).resolve().parents[1]
EX = ROOT / "examples" / "service"


# ------------------------------------------------------------------ 2a optimiser search
def test_small_region_is_searched_exhaustively_and_candidates_are_unchanged():
    from urbanova import optimise

    hs = box(0, 0, 30, 20)
    cands, search = optimise.tree_search(hs, box(-30, -30, 60, 60), optimise.EMPTY, reach=12.0)
    assert search["mode"] == "exhaustive" and search["grid_step_used_m"] == search["grid_step_requested_m"]
    assert search["candidates_evaluated"] == len(cands) <= search["max_candidates"]
    assert [p.coords[0] for p in cands] == [p.coords[0] for p in optimise.tree_candidates(hs, box(-30, -30, 60, 60), optimise.EMPTY, reach=12.0)]


def test_large_region_reports_a_capped_search():
    from urbanova import optimise

    hs = box(0, 0, 400, 300)
    cands, search = optimise.tree_search(hs, None, optimise.EMPTY, reach=20.0)
    assert search["mode"] == "capped" and search["grid_step_used_m"] > search["grid_step_requested_m"]
    assert len(cands) <= search["max_candidates"] * 1.1  # the step keeps the count near the limit


def test_shade_search_reports_centres_and_rotations():
    from test_stage_s12 import _sun_from_south_west  # noqa: F401  (same fixture data as the S12 placement test)
    from urbanova import optimise

    hs = box(0, 0, 40, 25)
    tg = [{"hour": 12, "geom": hs, "near_m": 0.0}]
    g, s, search = optimise.shade_search(hs, 200.0, tg, _sun_from_south_west(), 3.5)
    assert search["method"] == "centres_rotations" and search["centres_evaluated"] > 0 and 0.0 in search["rotations"]
    g2, s2 = optimise.place_shade(hs, 200.0, tg, _sun_from_south_west(), 3.5)
    assert s == s2 and g.equals(g2)  # the wrapper chooses exactly the same shape


def test_search_reaches_the_recommendation_in_the_result():
    from urbanova.engine.contract import Recommendation

    rec = {"id": "r", "finding_id": "f", "title": "t", "problem": "p", "intervention": "i", "expected_direction": "d", "required_inputs": [],
           "tradeoffs": [], "evaluation_method": "m", "target": {}, "review_status": "proposed",
           "search": {"method": "grid_greedy", "grid_step_requested_m": 4.0, "grid_step_used_m": 6.3, "candidates_evaluated": 1500,
                      "max_candidates": 1500, "mode": "capped"}}
    from urbanova.engine.api import _rec

    assert Recommendation.model_validate(_rec(rec)).search.grid_step_used_m == 6.3


# ------------------------------------------------------------------ 2b caches
def test_two_tenants_never_share_an_answer(env):
    from urbanova.ai import llm

    with llm.cache_scope("org-a"):
        llm.cache_put("same-key", {"blocks": "A"})
        assert llm.cache_get("same-key") == {"blocks": "A"}
    with llm.cache_scope("org-b"):
        assert llm.cache_get("same-key") is None
    assert llm.cache_get("same-key") is None  # the prototype's unscoped cache is separate too
    names = [p.name for p in (env.cache_dir / "llm").iterdir()]
    assert not any("org-a" in n or "org-b" in n for n in names)  # no raw tenant id in paths


def test_expired_answers_are_not_returned_and_are_swept(env, monkeypatch):
    from urbanova.ai import llm

    with llm.cache_scope("org-a"):
        llm.cache_put("k", {"x": 1})
        f = llm._cache_file("k")
    old = time.time() - 25 * 3600
    os.utime(f, (old, old))
    with llm.cache_scope("org-a"):
        assert llm.cache_get("k") is None
    with llm.cache_scope("org-a"):
        llm.cache_put("k2", {"x": 2})
        f2 = llm._cache_file("k2")
    os.utime(f2, (old, old))
    stale_tmp = f2.parent / ".k3.json.abc.tmp"
    stale_tmp.write_text("{half", encoding="utf-8")
    os.utime(stale_tmp, (old, old))
    fresh_tmp = f2.parent / ".k4.json.def.tmp"
    fresh_tmp.write_text("{in progress", encoding="utf-8")
    assert llm.sweep_cache() == 2 and not f2.exists() and not stale_tmp.exists() and fresh_tmp.exists()


def test_the_cache_can_be_switched_off(env, monkeypatch):
    from urbanova.ai import llm

    monkeypatch.setenv("URBANOVA_LLM_CACHE", "off")
    llm.cache_put("k", {"x": 1})
    assert llm.cache_get("k") is None and not list((env.cache_dir / "llm").rglob("*.json"))


def test_an_interrupted_write_leaves_the_old_file(tmp_path, monkeypatch):
    from urbanova import atomic

    target = tmp_path / "entry.json"
    atomic.write_text_atomic(target, '{"v": 1}')

    def crash(*a, **k):
        raise OSError("disk pulled out")

    monkeypatch.setattr(atomic.os, "replace", crash)
    with pytest.raises(OSError):
        atomic.write_text_atomic(target, '{"v": 2, "long": "' + "x" * 10000 + '"}')
    assert json.loads(target.read_text()) == {"v": 1} and not list(tmp_path.glob("*.tmp"))


def test_old_provider_responses_are_refetched(env):
    from urbanova import recording
    from urbanova.providers import base

    with recording.use(recording.MemoryRecorder()):
        base.write_cache("osm_overpass", "k", {"q": 1}, {"elements": []})
        assert base.read_cache("osm_overpass", "k") is not None
        p = base._cache_path("osm_overpass", "k")
        data = json.loads(p.read_text())
        data["retrieved_at"] = "2020-01-01T00:00:00+00:00"  # older than the 168 h of osm_overpass
        p.write_text(json.dumps(data))
        assert base.read_cache("osm_overpass", "k") is None
        base.write_cache("manual_upload", "k", {}, {"x": 1})  # no cache_ttl_h: kept as before
        p2 = base._cache_path("manual_upload", "k")
        d2 = json.loads(p2.read_text())
        d2["retrieved_at"] = "2020-01-01T00:00:00+00:00"
        p2.write_text(json.dumps(d2))
        assert base.read_cache("manual_upload", "k") is not None


def _files(root: Path) -> set[str]:
    return {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file() and not p.relative_to(root).as_posix().startswith("cache/")}


def test_no_client_data_is_kept_after_service_calls(env, monkeypatch, tmp_path_factory):
    from urbanova import engine
    from urbanova.ai import llm
    from urbanova.service import handlers
    from urbanova.service.models import AnalyseRequest, AskRequest, InsightsRequest

    monkeypatch.setattr(env, "offline", False)  # only the mocked AI endpoint is reached below
    monkeypatch.setenv("URBANOVA_LLM_GROQ_API_KEY", "test-key-not-real")
    monkeypatch.setenv("URBANOVA_LLM_PROVIDERS", "groq")
    monkeypatch.setenv("URBANOVA_LLM_GROQ_MODELS", "openai/gpt-oss-120b")

    def fake_post(url, json=None, headers=None, timeout=None):
        return httpx.Response(200, json={"choices": [{"message": {"content": "{}"}}], "usage": {"prompt_tokens": 1, "completion_tokens": 1}},
                              request=httpx.Request("POST", url))

    monkeypatch.setattr(llm.httpx, "post", fake_post)
    before = _files(env.data_dir)
    result = json.loads((EX / "analyse.response.sample_site.json").read_text(encoding="utf-8"))["result"]
    common = {"tenant_id": "org-a", "result": result, "design_id": "baseline", "ai_allowed": True}
    out = handlers.insights(InsightsRequest.model_validate(common))
    assert out["generated_by"] in ("ai", "fallback")
    handlers.ask(AskRequest.model_validate({**common, "question": "How large is hotspot 1?"}))
    with handlers.engine_call("org-a"):
        pdf = ROOT / "samples" / "sample_planning_conditions.pdf"
        engine.extract_rules(pdf.name, pdf.read_bytes())
    monkeypatch.setattr(env, "offline", True)
    req = json.loads((EX / "analyse.request.sample_site.json").read_text(encoding="utf-8"))
    req["request"]["designs"] = req["request"]["designs"][:1]
    req["request"].pop("compare", None)
    handlers.analyse_into(AnalyseRequest.model_validate(req), tmp_path_factory.mktemp("job_out"))  # the service's temp folder, outside the data folder
    assert _files(env.data_dir) == before, "the engine kept files outside its caches"


# ------------------------------------------------------------------ 2c shape model
@pytest.fixture()
def model_copy(tmp_path, monkeypatch):
    """A tiny model and its card, so the integrity checks run everywhere. The real weights are not in git (switched
    off since S14; rebuilt by scripts/train_feature_classifier.py train), so CI and the image do not have them."""
    import joblib
    import sklearn
    from sklearn.tree import DecisionTreeClassifier

    from urbanova import shape_model

    m, c = tmp_path / "m.joblib", tmp_path / "m.json"
    joblib.dump(DecisionTreeClassifier(random_state=0).fit([[0.0], [1.0]], [0, 1]), m)
    c.write_text(json.dumps({"version": "test", "sha256": shape_model.file_sha256(m), "sklearn_version": sklearn.__version__}),
                 encoding="utf-8")
    monkeypatch.setattr(shape_model, "MODEL_FILE", m)
    monkeypatch.setattr(shape_model, "CARD_FILE", c)
    shape_model.load.cache_clear()
    yield m, c
    shape_model.load.cache_clear()


def test_a_model_matching_its_card_is_loaded(model_copy):
    from urbanova import shape_model

    assert shape_model.integrity()[0] == "ok"
    model, card = shape_model.load()
    assert model is not None and card["sha256"]


def test_the_shipped_model_matches_its_card_where_installed():
    from urbanova import shape_model

    if not shape_model.MODEL_FILE.exists():
        pytest.skip("model weights not installed (not in git; scripts/train_feature_classifier.py train)")
    assert shape_model.integrity()[0] == "ok"


def test_one_changed_byte_is_refused(model_copy):
    from urbanova import shape_model

    m, _ = model_copy
    b = bytearray(m.read_bytes())
    b[len(b) // 2] ^= 0xFF
    m.write_bytes(bytes(b))
    status, reason = shape_model.integrity()
    assert status == "fail" and "does not match" in reason
    assert shape_model.load()[0] is None


def test_a_card_without_sha256_is_refused(model_copy):
    from urbanova import shape_model

    _, c = model_copy
    card = json.loads(c.read_text(encoding="utf-8"))
    card.pop("sha256")
    c.write_text(json.dumps(card), encoding="utf-8")
    assert shape_model.integrity()[0] == "fail" and shape_model.load()[0] is None
