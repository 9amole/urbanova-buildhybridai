"""Evaluate the S12 placement optimiser and the exact budget package (offline, synthetic hot day).

For the synthetic sample site and the New Cairo case-study designs, the intervention module runs twice: with optimised
placement and with even spacing only (the S3 generators). It reports, per hotspot and intervention intensity, the
measured effect of the optimised option against the evenly spaced one; the package chosen by the exact search against
the earlier greedy rule; and the run time. Effects are the engine's own measured benefit units (partial re-runs).

    python scripts/eval_optimiser.py            → validation/optimiser_eval.json and a Markdown summary on stdout
"""

from __future__ import annotations

import csv
import json
import statistics
import sys
import tempfile
import time
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tests"))

from shapely.geometry import shape  # noqa: E402

from test_stage_s2 import hot_day  # noqa: E402  (the synthetic hot day of the test suite)
from urbanova import cost  # noqa: E402
from urbanova.analysis.common import Context  # noqa: E402
from urbanova.engine.core import run_design  # noqa: E402

MODS = ["urban_form", "solar_shade", "heat_stress", "hotspots", "interventions"]
CASE = ROOT / "case_studies" / "new_cairo_nc01"
DESIGNS = [
    ("Synthetic sample site", ROOT / "samples" / "sample_site_boundary.geojson", ROOT / "samples" / "sample_plan_baseline.geojson", ROOT / "samples" / "sample_rates_TEST_ONLY.csv"),
    ("New Cairo NC-01 baseline", CASE / "nc01_site_boundary.geojson", CASE / "nc01_baseline_plan.geojson", CASE / "nc01_unit_rates_TEST_ONLY.csv"),
    ("New Cairo NC-01 alternative", CASE / "nc01_site_boundary.geojson", CASE / "nc01_alternative_full.geojson", CASE / "nc01_unit_rates_TEST_ONLY.csv"),
]


def _rates(path: Path) -> list[dict]:
    with open(path, encoding="utf-8") as fh:
        return [{**cost.validate_rate(r), "id": f"rat_{i}"} for i, r in enumerate(csv.DictReader(fh))]


def _context(boundary: Path, plan: Path, rates: Path, optimised: bool, budget: float | None, currency: str | None) -> Context:
    b = json.loads(boundary.read_text(encoding="utf-8"))["features"][0]["geometry"]
    c = shape(b).centroid
    cfg = {"solar_date": "2025-07-21", "optimised_placement": optimised}
    if budget:
        cfg |= {"budget_amount": budget, "budget_currency": currency}
    ctx = Context(project={"id": "p", "latitude": c.y, "longitude": c.x, "boundary": b}, scenario={"id": "s", "name": plan.stem, "features": json.loads(plan.read_text(encoding="utf-8"))},
                  config=cfg, run_id="r", out_dir=Path(tempfile.mkdtemp()), rules={"verified": {}, "unverified_count": 0, "ambiguities": []})
    ctx.shared["hot_day"] = hot_day()
    ctx.rates = _rates(rates)
    return ctx


def _run(*args) -> tuple[dict, float]:
    ctx = _context(*args)
    t = time.perf_counter()
    out = run_design(ctx, MODS)
    return out["module_status"]["interventions"]["details"], time.perf_counter() - t


def evaluate(name, boundary, plan, rates) -> dict:
    grid_det, t_grid = _run(boundary, plan, rates, False, None, None)
    # Budget: half of the summed most expensive priced option per hotspot, in the most common currency (a stated, arbitrary test budget).
    priced = [o for h in grid_det["per_hotspot"] for o in h["options"] if o["cost"].get("status") == "priced" and not o["separate"]]
    cur = max({o["cost"]["currency"] for o in priced}, key=[o["cost"]["currency"] for o in priced].count) if priced else None
    budget = round(0.5 * sum(max((o["cost"]["typical"] for o in h["options"] if o in priced and o["cost"]["currency"] == cur), default=0) for h in grid_det["per_hotspot"]), 0) or None
    det, t_opt = _run(boundary, plan, rates, True, budget, cur)
    rows = []
    for h in det["per_hotspot"]:
        for o in h["options"]:
            if o["placement"] != "optimised":
                continue
            g = next((x for x in h["options"] if x["placement"] == "grid" and x["intervention_id"] == o["intervention_id"] and x["intensity"] == o["intensity"]), None)
            rows.append({"hotspot": h["hotspot_number"], "intervention": o["intervention_id"], "intensity": o["intensity_label"],
                         "grid_quantity": g["quantity"]["value"] if g else None, "optimised_quantity": o["quantity"]["value"],
                         "grid_change_pct": g["effect"]["change_pct"] if g else None, "optimised_change_pct": o["effect"]["change_pct"],
                         "vs_grid_pct": o.get("vs_grid_pct"), "unit": o["effect"]["unit"]})
    pkg = det.get("package") or {}
    tried = sum(1 for h in det["per_hotspot"] for o in h["options"] if o["intervention_id"] in ("I1", "I2") and o["placement"] == "grid")
    return {"design": name, "hotspots_optimised": len(det["per_hotspot"]), "grid_options_I1_I2": tried, "optimised_options": len(rows), "rows": rows,
            "median_vs_grid_pct": statistics.median([r["vs_grid_pct"] for r in rows if r["vs_grid_pct"] is not None]) if any(r["vs_grid_pct"] is not None for r in rows) else None,
            "fewer_units_same_effect": sum(1 for r in rows if r["grid_quantity"] and r["optimised_quantity"] < r["grid_quantity"] and (r["vs_grid_pct"] or 0) >= 0),
            "package": {"budget": pkg.get("budget"), "status": pkg.get("status"), "exact_sum_change_pct": pkg.get("sum_change_pct"),
                        "greedy_sum_change_pct": (pkg.get("greedy_comparison") or {}).get("sum_change_pct"), "combinations_checked": pkg.get("combinations_checked")},
            "seconds": {"even_spacing_only": round(t_grid, 1), "with_optimiser_and_package": round(t_opt, 1)}}


def main() -> None:
    res = {"generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "hot_day": "synthetic (tests/test_stage_s2.hot_day)", "designs": [evaluate(*d) for d in DESIGNS]}
    out = ROOT / "validation" / "optimiser_eval.json"
    out.write_text(json.dumps(res, indent=1, ensure_ascii=False), encoding="utf-8")
    print(f"Wrote {out.relative_to(ROOT)}\n")
    print("| Design | Hotspots | Optimised options (of I1/I2 tried) | Median gain vs. even spacing | Same effect with fewer units | Package: exact vs. greedy (summed % reduction) | Run time even / optimised |")
    print("|---|---|---|---|---|---|---|")
    for d in res["designs"]:
        p = d["package"]
        pk = f"{p['exact_sum_change_pct']} vs. {p['greedy_sum_change_pct']} ({p['combinations_checked']} combinations)" if p["status"] == "draft" else (p["status"] or "no budget")
        print(f"| {d['design']} | {d['hotspots_optimised']} | {d['optimised_options']} of {d['grid_options_I1_I2']} | "
              f"{'+' if (d['median_vs_grid_pct'] or 0) >= 0 else ''}{d['median_vs_grid_pct']} % | {d['fewer_units_same_effect']} | {pk} | "
              f"{d['seconds']['even_spacing_only']} s / {d['seconds']['with_optimiser_and_package']} s |")


if __name__ == "__main__":
    main()
