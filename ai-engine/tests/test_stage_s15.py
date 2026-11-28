"""Stage S15: what-if changes from a form or a sentence, saved as drafts. Offline (the model endpoint is mocked)."""

import json

import pytest
from shapely.geometry import shape

from conftest import SAMPLES, make_project
from test_stage_s4 import SENTINEL, _fake, ai_env  # noqa: F401  (fixture)

LAT, LON = 30.12, 31.85
SITE = json.loads((SAMPLES / "sample_site_boundary.geojson").read_text(encoding="utf-8"))["features"][0]["geometry"]
PLAN = json.loads((SAMPLES / "sample_plan_baseline.geojson").read_text(encoding="utf-8"))


# ------------------------------------------------------------------ the change itself (no AI)
@pytest.mark.parametrize("req, msg", [
    ({"action": "demolish", "target": {"site": True}}, "Unknown action"),
    ({"action": "add_trees", "target": {"site": True}, "amount": 2}, "between 4 and 20"),
    ({"action": "add_shade", "target": {"site": True}, "amount": 1.5}, "between 0.1 and 1"),
    ({"action": "add_trees", "target": {}}, "Say where"),
    ({"action": "add_trees", "target": {"edge": "up"}}, "edge must be"),
    ({"action": "add_trees", "target": {"edge": "south", "site": True}}, "Say where"),
    ({"action": "add_trees", "target": {"hotspot": 9}}, "no hotspot 9"),
])
def test_requests_are_checked_with_plain_messages(req, msg):
    from urbanova import whatif

    with pytest.raises(whatif.ChangeError, match=msg):
        whatif.normalise(req, hotspot_numbers=[1, 2])


def test_trees_along_the_south_edge_go_only_into_that_strip():
    from urbanova import geo
    from urbanova.engine import propose_change

    out = propose_change(PLAN, {"latitude": LAT, "longitude": LON, "boundary": SITE},
                         {"action": "add_trees", "target": {"edge": "south", "depth_m": 20}, "amount": 8})
    new = [f for f in out["features"]["features"] if f["properties"].get("what_if") == "add_trees"]
    assert new and len(new) == out["changes"][0]["quantity"] and all(f["properties"]["review_status"] == "proposed" for f in new)
    crs = geo.utm_crs_for(LAT, LON)
    miny = geo.to_local(shape(SITE), crs).bounds[1]
    assert all(geo.to_local(shape(f["geometry"]), crs).y <= miny + 20 for f in new)
    assert out["description"] == "Add trees 8 m apart along the south edge of the site (20 m deep)."
    assert len(out["features"]["features"]) == len(PLAN["features"]) + len(new)  # the input design is not changed in place
    assert len(PLAN["features"]) == len(json.loads((SAMPLES / "sample_plan_baseline.geojson").read_text(encoding="utf-8"))["features"])


def test_parking_is_removed_and_impossible_changes_say_why():
    from urbanova.engine import EngineInputError, propose_change

    site = {"latitude": LAT, "longitude": LON, "boundary": SITE}
    out = propose_change(PLAN, site, {"action": "reduce_parking", "target": {"site": True}, "amount": 0.5})
    assert out["changes"][0]["quantity"] > 0 and out["changes"][0]["unit"] == "m² of parking removed"
    no_parking = {"type": "FeatureCollection", "features": [f for f in PLAN["features"] if f["properties"].get("feature_type") != "parking"]}
    with pytest.raises(EngineInputError) as e:
        propose_change(no_parking, site, {"action": "reduce_parking", "target": {"site": True}})
    assert "no parking there" in str(e.value.errors)
    with pytest.raises(EngineInputError):
        propose_change(PLAN, {"latitude": LAT, "longitude": LON}, {"action": "add_trees", "target": {"site": True}})  # no boundary


# ------------------------------------------------------------------ the sentence (AI, mocked)
def test_a_sentence_becomes_a_checked_request(ai_env, monkeypatch):
    from urbanova.ai import change

    fake = _fake(monkeypatch, {"groq": [("ok", {"request": {"action": "add_trees", "target": {"edge": "south"}, "amount": 8}})], "openrouter": []})
    r = change.parse("ازرع أشجار كل 8 متر على الحد الجنوبي", [1, 2])
    assert r["request"] == {"action": "add_trees", "target": {"edge": "south", "depth_m": 15.0}, "amount": 8.0}
    assert r["description"].startswith("Add trees 8 m apart") and fake.calls == ["groq"]
    again = change.parse("ازرع أشجار كل 8 متر على الحد الجنوبي", [1, 2])
    assert again["cached"] and fake.calls == ["groq"]


@pytest.mark.parametrize("reply, msg", [
    ({"refuse": "a temperature prediction"}, "Not understood"),
    ({"request": {"action": "add_trees", "target": {"hotspot": 7}}}, "no hotspot 7"),
    ({"request": {"action": "delete_buildings", "target": {"site": True}}}, "Unknown action"),
    ("not json", "Not understood"),
])
def test_refusals_and_bad_model_output_never_become_changes(ai_env, monkeypatch, reply, msg):
    from urbanova.ai import change

    _fake(monkeypatch, {"groq": [("ok", reply)], "openrouter": []})
    with pytest.raises(change.ChangeParseError, match=msg):
        change.parse(f"how much cooler will it be {msg}", [1, 2])


def test_without_a_model_the_user_is_sent_to_the_form(monkeypatch):
    from urbanova.ai import change, llm

    monkeypatch.setattr(llm, "available", lambda *a, **k: [])
    with pytest.raises(change.ChangeParseError, match="Use the form"):
        change.parse("add trees", [])


# ------------------------------------------------------------------ the app
def _project_with_baseline(client, auth):
    from test_acceptance import baseline_with_plan

    pid = make_project(client, auth)
    baseline_with_plan(client, auth, pid)
    return pid


def test_form_change_is_saved_as_a_draft_that_is_not_analysed(client, auth):
    pid = _project_with_baseline(client, auth)
    r = client.post(f"/api/v1/projects/{pid}/what-if/draft", headers=auth,
                    json={"request": {"action": "add_shade", "target": {"edge": "west", "depth_m": 25}, "amount": 0.3}})
    assert r.status_code == 201, r.text
    s = r.json()["scenario"]
    assert s["status"] == "draft" and s["name"].startswith("Draft: Add shade structures over 30 %")
    full = client.get(f"/api/v1/scenarios/{s['id']}", headers=auth).json()
    assert full["modifications"][0]["event"] == "what_if" and full["modifications"][0]["request"]["action"] == "add_shade"
    run = client.post(f"/api/v1/projects/{pid}/analysis-runs", headers=auth, json={"scenario_id": s["id"], "config": {}})
    assert run.status_code == 422  # a draft is analysed only after approval


def test_words_need_the_project_ai_switch(client, auth):
    pid = _project_with_baseline(client, auth)
    r = client.post(f"/api/v1/projects/{pid}/what-if/parse", headers=auth, json={"text": "add trees along the south edge"})
    assert r.status_code == 422 and "Switch AI text on" in r.json()["detail"]
