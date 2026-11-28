"""Stage S12: optimised placement of trees and shade, and the exact budget package. Offline (synthetic hot day)."""

import math
from pathlib import Path

import pytest
from shapely.geometry import Point, box, shape

from test_stage_s2 import sample_context

MODS = ["urban_form", "solar_shade", "heat_stress", "hotspots", "interventions"]


# ------------------------------------------------------------------ the placement optimiser on its own
def _sun_from_south_west():
    # One hour, sun at 45° elevation in the south-west (azimuth 225°): a 6 m tree's canopy shadow falls 6 m to the north-east.
    return {12: (45.0, 225.0)}


def test_trees_go_where_their_shadow_lands_on_the_hot_surface():
    from urbanova import optimise

    target = box(0, 0, 10, 10)
    tg = [{"hour": 12, "geom": target, "near_m": 0.0}]
    cands = [Point(x, y) for y in range(-12, 12, 2) for x in range(-12, 12, 2)]
    pts, gain = optimise.place_trees(1, cands, tg, _sun_from_south_west(), radius=3.0, height=6.0, min_spacing=6.0)
    dx = -math.sin(math.radians(225)) * 6.0 / math.tan(math.radians(45))  # +4.24 m east and north
    shadow_centre = Point(pts[0].x + dx, pts[0].y + dx)
    assert target.buffer(-2.9).contains(shadow_centre)  # the whole shadow falls on the target
    assert gain == pytest.approx(math.pi * 9, rel=0.1)  # one whole canopy shadow, counted on the 1 m raster
    # The tree itself stands south-west of where it shades: a grid tree inside the square would shade partly outside it.
    assert pts[0].x < shadow_centre.x and pts[0].y < shadow_centre.y


def test_greedy_beats_even_spacing_on_its_proxy_keeps_spacing_and_is_deterministic():
    from urbanova import optimise

    target = box(0, 0, 30, 12)
    tg = [{"hour": 12, "geom": target, "near_m": 0.0}]
    cands = optimise.tree_candidates(target, box(-30, -30, 60, 60), optimise.EMPTY, reach=12.0)
    grid = [Point(x, 10.5) for x in (4.5, 13.5, 22.5)]  # an even row along the north edge: shadows fall partly off the target
    a, ga = optimise.place_trees(3, cands, tg, _sun_from_south_west(), 3.0, 6.0, 6.0)
    b, gb = optimise.place_trees(3, cands, tg, _sun_from_south_west(), 3.0, 6.0, 6.0)
    assert [p.wkt for p in a] == [p.wkt for p in b] and ga == gb
    assert ga > optimise.coverage(grid, tg, _sun_from_south_west(), 3.0, 6.0)
    assert ga == pytest.approx(3 * math.pi * 9, rel=0.1)  # three whole shadows on the target: the maximum
    assert all(p.distance(q) >= 6.0 - 1e-9 for i, p in enumerate(a) for q in a[i + 1:])
    assert ga == pytest.approx(optimise.coverage(a, tg, _sun_from_south_west(), 3.0, 6.0), rel=1e-9)


def test_shade_is_never_worse_than_the_grid_shape_on_the_proxy():
    from urbanova import interventions, optimise

    hs = box(0, 0, 40, 10)
    tg = [{"hour": 12, "geom": box(0, 0, 20, 10), "near_m": 0.0}]  # only the west half is hot
    fallback = interventions.shrink_to(hs, 200.0)
    g, s = optimise.place_shade(hs, 200.0, tg, _sun_from_south_west(), 3.5, fallback)
    assert 0.9 * 200 <= g.area <= 1.1 * 200 and hs.buffer(1e-6).contains(g)  # screened on the raster, kept within 10 % exactly
    assert s > optimise._score(fallback, tg, optimise._offsets(tg, _sun_from_south_west(), 3.5))


# ------------------------------------------------------------------ the exact package
def _opt(oid, pct, cost):
    return {"id": oid, "separate": False, "roles": [], "effect": {"change_pct": pct}, "benefit_per_cost": pct / cost,
            "cost": {"status": "priced", "currency": "XTS", "typical": cost, "low": cost, "high": cost}}


def test_exact_package_finds_the_best_combination_the_greedy_rule_misses():
    from urbanova import interventions

    h1 = {"options": [_opt("a1", 10, 10), _opt("a2", 70, 90)]}   # a1 is the best value (1 % per unit of cost)
    h2 = {"options": [_opt("b1", 50, 85), _opt("b2", 5, 100)]}   # b2 is dominated by b1
    h1["options"][0]["roles"], h2["options"][0]["roles"] = ["best_value"], ["best_value"]
    chosen, checked = interventions.choose_package([h1, h2], 100.0, "XTS")
    greedy = interventions.greedy_package([h1, h2], 100.0, "XTS")
    assert [o["id"] for o in greedy] == ["a1", "b1"]  # 60 % for 95
    assert [o["id"] for o in chosen] == ["a2"]  # 70 % for 90: better within the same budget
    assert checked == 3 * 2  # dominated b2 left out: (none, a1, a2) × (none, b1)
    assert {o["id"] for o in interventions.choose_package([h1, h2], 200.0, "XTS")[0]} == {"a2", "b1"}


def test_package_never_exceeds_the_budget_and_prefers_the_cheaper_tie():
    from urbanova import interventions

    hs = [{"options": [_opt("x", 20, 50), _opt("y", 20, 40)]}]
    chosen, _ = interventions.choose_package(hs, 45.0, "XTS")
    assert [o["id"] for o in chosen] == ["y"]
    assert interventions.choose_package(hs, 10.0, "XTS")[0] == []


# ------------------------------------------------------------------ on the sample site
@pytest.fixture(scope="module")
def sample_run(tmp_path_factory):
    from urbanova.engine.core import run_design

    ctx = sample_context(tmp_path_factory.mktemp("s12"))
    return ctx, run_design(ctx, MODS)


def test_optimised_options_are_measured_and_never_worse_than_even_spacing(sample_run):
    _, out = sample_run
    per = out["module_status"]["interventions"]["details"]["per_hotspot"]
    opts = [o for h in per for o in h["options"]]
    optimised = [o for o in opts if o["placement"] == "optimised"]
    assert optimised and all(o["placement"] in ("grid", "optimised") for o in opts)
    for o in optimised:
        assert o["evaluation_run_id"] and o["effect"]["change"] > 0  # measured by a partial re-run, like every option
        grid = next((g for h in per for g in h["options"] if g["placement"] == "grid" and g["intervention_id"] == o["intervention_id"]
                     and g["intensity"] == o["intensity"] and g["recipe"]["hotspot_number"] == o["recipe"]["hotspot_number"]), None)
        if grid:
            fewer = o["quantity"]["value"] < grid["quantity"]["value"]
            assert o["effect"]["change"] >= grid["effect"]["change"] or fewer  # measured at least as good, or fewer units
            assert o["vs_grid_pct"] == pytest.approx(100 * (o["effect"]["change"] - grid["effect"]["change"]) / grid["effect"]["change"], abs=0.06)
    # The same placement is offered once per hotspot and intervention.
    keys = [(o["recipe"]["hotspot_number"], o["intervention_id"], str(o["recipe"]["geometry"])) for o in optimised]
    assert len(keys) == len(set(keys))


def test_an_optimised_recipe_replays_to_the_same_design(sample_run):
    from urbanova import interventions

    ctx, out = sample_run
    per = out["module_status"]["interventions"]["details"]["per_hotspot"]
    o = next(o for h in per for o in h["options"] if o["placement"] == "optimised" and o["intervention_id"] == "I1")
    designs = []
    for _ in range(2):
        d = interventions.Design(ctx.scenario["features"], ctx.local_crs)
        qty, _ = interventions.apply_recipe(d, o["recipe"], None, {}, None)
        designs.append(sorted(str(f["geometry"]) for f in d.fc["features"] if f["properties"].get("placement") == "optimised"))
        assert qty == o["quantity"]["value"]
    assert designs[0] == designs[1] and len(designs[0]) == o["quantity"]["value"]


def test_optimised_placement_can_be_switched_off(tmp_path):
    from urbanova.engine.core import run_design

    ctx = sample_context(tmp_path)
    ctx.config = {**ctx.config, "optimised_placement": False}
    out = run_design(ctx, MODS)
    opts = [o for h in out["module_status"]["interventions"]["details"]["per_hotspot"] for o in h["options"]]
    assert opts and all(o["placement"] == "grid" for o in opts)


def test_contract_1_3_accepts_the_setting_and_rejects_a_non_boolean():
    from urbanova.engine.contract import CONTRACT_VERSION, AnalysisRequest
    from urbanova.orchestrator import RunError, resolve_config

    assert CONTRACT_VERSION == "2.0"  # S20: the service contract (1.3 requests still accepted, below)
    req = AnalysisRequest.model_validate({"contract_version": "1.3", "site": {"latitude": 30.12, "longitude": 31.85}, "settings": {"optimised_placement": False}})
    assert req.settings.optimised_placement is False
    with pytest.raises(RunError):
        resolve_config({"latitude": 30.12, "longitude": 31.85}, {"optimised_placement": "yes"})
    assert Path(__file__).parent.joinpath("..", "schemas").resolve().exists()
