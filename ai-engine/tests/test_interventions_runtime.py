"""Run time of the intervention options (docs/plans/INTERVENTIONS_RUNTIME_PLAN.md): the faster optimiser gives the same
placements as before (A1, A2), the service can stop the module between options (A4), and the time budget (B). Offline."""

import heapq
import math
import random
import time

import numpy as np
import pytest
from shapely.geometry import Point, box

from test_stage_s2 import sample_context

MODS = ["urban_form", "solar_shade", "heat_stress", "hotspots", "interventions"]


# ------------------------------------------------------------------ A1 + A2: the same placements as the old optimiser
def _old_disc_cells(px_, x, y, r, t):
    """optimise.Proxy.disc_cells before S20 run-time work (verbatim)."""
    out = []
    dx, dy = px_.offs[t]
    for (px, py), rad in [((x + dx, y + dy), r)] + ([((x, y), r + px_.tg[t]["near_m"])] if px_.tg[t]["near_m"] > 0 else []):
        fi, fj = (py - px_.y0) / px_.cell - 0.5, (px - px_.x0) / px_.cell - 0.5
        ci, cj = int(round(fi)), int(round(fj))
        k = math.ceil(rad / px_.cell) + 1
        ii, jj = np.meshgrid(np.arange(ci - k, ci + k + 1), np.arange(cj - k, cj + k + 1), indexing="ij")
        d2 = ((ii - fi) * px_.cell) ** 2 + ((jj - fj) * px_.cell) ** 2
        keep = (d2 <= rad * rad) & (ii >= 0) & (jj >= 0) & (ii < px_.shape[0]) & (jj < px_.shape[1])
        out.append((ii[keep], jj[keep]))
    if len(out) == 1:
        return out[0]
    return np.concatenate([o[0] for o in out]), np.concatenate([o[1] for o in out])


def _old_gain(px_, x, y, r):
    n = 0
    for t, unc in enumerate(px_.uncovered):
        ii, jj = _old_disc_cells(px_, x, y, r, t)
        if ii.size:
            sel = np.zeros(px_.shape, bool)
            sel[ii, jj] = True
            n += int((unc & sel).sum()) if px_.tg[t]["near_m"] > 0 else int(unc[ii, jj].sum())
    return n * px_.cell ** 2


def _old_place_trees(n, cands, tg, positions, radius, height, min_spacing):
    """optimise.place_trees before S20 run-time work (verbatim, on the old raster helpers)."""
    from urbanova.optimise import Proxy

    px = Proxy(tg, positions, height)
    heap = [(-g, i) for i, p in enumerate(cands) if (g := _old_gain(px, p.x, p.y, radius)) > 0]
    heapq.heapify(heap)
    chosen, total = [], 0.0
    while heap and len(chosen) < n:
        _, i = heapq.heappop(heap)
        p = cands[i]
        if any(p.distance(q) < min_spacing - 1e-9 for q in chosen):
            continue
        g = _old_gain(px, p.x, p.y, radius)
        if heap and g < -heap[0][0] - 1e-9:
            heapq.heappush(heap, (-g, i))
            continue
        if g <= 0:
            break
        chosen.append(p)
        total += g
        for t, unc in enumerate(px.uncovered):
            ii, jj = _old_disc_cells(px, p.x, p.y, radius, t)
            unc[ii, jj] = False
    return chosen, total


@pytest.mark.parametrize("near_m", [0.0, 4.0])  # H1 targets, and H3 targets (a source also clears the deficit within D)
@pytest.mark.parametrize("seed", [1, 2, 3])
def test_new_place_trees_picks_exactly_what_the_old_one_did(seed, near_m):
    from urbanova import optimise

    rnd = random.Random(seed)
    targets = [box(rnd.uniform(0, 40), rnd.uniform(0, 40), rnd.uniform(45, 90), rnd.uniform(45, 90)).difference(
        Point(rnd.uniform(20, 60), rnd.uniform(20, 60)).buffer(rnd.uniform(3, 12))) for _ in range(3)]
    positions = {10 + k: (rnd.uniform(20, 80), rnd.uniform(60, 300)) for k in range(3)}
    tg = [{"hour": 10 + k, "geom": g, "near_m": near_m} for k, g in enumerate(targets)]
    step = rnd.choice([2.0, 2.39, 5.44])  # used steps seen on NC-01, so candidates fall at odd raster offsets
    cands = [Point(x, y) for y in np.arange(-10.3, 100, step) for x in np.arange(-9.7, 100, step)]
    new, g_new = optimise.place_trees(60, cands, tg, positions, 3.0, 6.0, 6.0)
    old, g_old = _old_place_trees(60, cands, tg, positions, 3.0, 6.0, 6.0)
    assert [p.wkt for p in new] == [p.wkt for p in old] and g_new == g_old
    assert optimise.coverage(new, tg, positions, 3.0, 6.0) == g_old


def test_spacing_exactly_at_the_limit_is_allowed():
    from urbanova import optimise

    tg = [{"hour": 12, "geom": box(0, 0, 60, 4), "near_m": 0.0}]
    cands = [Point(x, 2) for x in range(0, 60, 6)]  # 6 m apart: exactly the minimum spacing
    pts, _ = optimise.place_trees(10, cands, tg, {12: (89.0, 180.0)}, 3.0, 6.0, 6.0)
    assert len(pts) == 10


# ------------------------------------------------------------------ A4 and B on the sample project
def test_the_service_can_stop_the_options_between_two_options(tmp_path, monkeypatch):
    from urbanova import interventions
    from urbanova.engine import AnalysisCancelled
    from urbanova.engine.core import run_design
    from urbanova.service.jobs import CancelToken

    ctx = sample_context(tmp_path)
    ctx.cancel = token = CancelToken(600)
    calls = []
    real = interventions._option

    def option(*a, **k):
        calls.append(1)
        token.cancel("client_gone")  # cancelled while the first option is measured
        return real(*a, **k)

    monkeypatch.setattr(interventions, "_option", option)
    with pytest.raises(AnalysisCancelled) as e:
        run_design(ctx, MODS)
    assert e.value.reason == "client_gone" and len(calls) == 1  # stopped at the next option, not at the end of the module


def test_a_spent_budget_leaves_the_hotspots_out_with_a_note(tmp_path):
    from urbanova.engine.core import run_design

    ctx = sample_context(tmp_path)
    ctx.deadline = time.monotonic() - 1
    st = run_design(ctx, MODS)["module_status"]["interventions"]
    det = st["details"]
    assert st["status"] == "partial" and det["per_hotspot"] == []
    assert any("time budget" in n for n in det["not_optimised"]) and any("time budget ran out" in w for w in st["warnings"])


def test_a_budget_running_out_mid_hotspot_keeps_its_even_spacing_options(tmp_path, monkeypatch):
    from urbanova import interventions
    from urbanova.engine.core import run_design

    ctx = sample_context(tmp_path)
    answers = iter([False])  # in budget when hotspot 1 starts, used up at its first optimised placement
    monkeypatch.setattr(interventions, "over_budget", lambda c: next(answers, True))
    st = run_design(ctx, MODS)["module_status"]["interventions"]
    det = st["details"]
    first = det["per_hotspot"][0]
    assert len(det["per_hotspot"]) == 1 and first["options"]
    assert all(o["placement"] == "grid" for o in first["options"]) and interventions.BUDGET_NOTE in first["notes"]
    assert st["status"] == "partial" and any("time budget" in n for n in det["not_optimised"])


def test_the_budget_is_a_fair_share_of_the_time_left_less_the_reserve():
    from urbanova import basis
    from urbanova.engine.api import _design_deadline
    from urbanova.service.jobs import CancelToken

    assert _design_deadline(None, 0, 2) is None  # CLI and app: no budget
    reserve = basis.get("interventions.time_budget_reserve_s")["value"]
    token = CancelToken(840)
    now = time.monotonic()
    first, last = _design_deadline(token, 0, 2), _design_deadline(token, 1, 2)
    assert first - now == pytest.approx((840 - reserve) / 2, abs=1)
    assert last - now == pytest.approx(840 - reserve, abs=1)
    assert _design_deadline(CancelToken(10), 0, 1) <= time.monotonic() + 0.1  # less time left than the reserve: spent at once
