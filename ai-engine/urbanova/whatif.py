"""What-if design changes (stage S15): apply one structured change to a copy of a design.

A change request says what to do, where and how much:

    {"action": "add_trees" | "add_shade" | "convert_paving" | "reduce_parking",
     "target": {"edge": "north" | "south" | "east" | "west", "depth_m": 2–100} | {"hotspot": N} | {"feature_ids": [...]} | {"site": true},
     "amount": number (trees: spacing in m, 4–20; shade: share of the area covered, 0.1–1; paving / parking: share, 0.1–1)}

It is applied with the same generators as the measured intervention options (interventions.GENERATORS: even tree grid,
shade structure, paving converted to planting, parking removed), so a what-if design is built exactly like a
catalogue option. The result is a new design to be saved as a DRAFT scenario, analysed only after a person approves
it. Nothing is predicted here: the effect is known only after the draft is approved and analysed.

The request can come from a form or from a sentence parsed by AI (urbanova/ai/change.py); both end up here, and
this module checks every field, so an AI parse can never ask for anything a form could not.
"""

from __future__ import annotations

import copy

from shapely.geometry import box, shape
from shapely.ops import unary_union

from . import geo
from .interventions import GENERATORS, POLY, Design, catalogue

ACTIONS = {
    # action: (intervention, amount meaning, (min, max), default, quantity unit)
    "add_trees": ("I1", "spacing between trees (m)", (4.0, 20.0), 9.0, "trees"),
    "add_shade": ("I2", "share of the area covered by shade structures", (0.1, 1.0), 0.5, "m² of shade structure"),
    "convert_paving": ("I3", "share of the paving converted to planting", (0.1, 1.0), 0.25, "m² of planting"),
    "reduce_parking": ("I5", "share of the parking removed", (0.1, 1.0), 0.25, "m² of parking removed"),
}
SIDES = ("north", "south", "east", "west")
DEPTH_RANGE, DEFAULT_DEPTH = (2.0, 100.0), 15.0


class ChangeError(ValueError):
    pass


def normalise(req: dict, hotspot_numbers: list[int] | None = None) -> dict:
    """A checked, complete copy of the request; ChangeError with a plain message otherwise."""
    if not isinstance(req, dict):
        raise ChangeError("A change request must be an object.")
    action = req.get("action")
    if action not in ACTIONS:
        raise ChangeError(f"Unknown action {action!r}; use one of: {', '.join(ACTIONS)}.")
    _, meaning, (lo, hi), default, _ = ACTIONS[action]
    amount = req.get("amount", default)
    try:
        amount = float(default if amount is None else amount)
    except (TypeError, ValueError):
        raise ChangeError(f"The amount must be a number ({meaning}).")
    if not lo <= amount <= hi:
        raise ChangeError(f"The amount must be between {lo:g} and {hi:g} ({meaning}); got {amount:g}.")
    t = req.get("target")
    if not isinstance(t, dict) or len([k for k in ("edge", "hotspot", "feature_ids", "site") if k in t]) != 1:
        raise ChangeError("Say where: one of an edge of the site, a hotspot number, chosen features, or the whole site.")
    if "edge" in t:
        if t["edge"] not in SIDES:
            raise ChangeError(f"The edge must be one of {', '.join(SIDES)}.")
        depth = t.get("depth_m", DEFAULT_DEPTH)
        try:
            depth = float(DEFAULT_DEPTH if depth is None else depth)
        except (TypeError, ValueError):
            raise ChangeError("The edge depth must be a number of metres.")
        if not DEPTH_RANGE[0] <= depth <= DEPTH_RANGE[1]:
            raise ChangeError(f"The edge depth must be between {DEPTH_RANGE[0]:g} and {DEPTH_RANGE[1]:g} m.")
        target = {"edge": t["edge"], "depth_m": depth}
    elif "hotspot" in t:
        try:
            n = int(t["hotspot"])
        except (TypeError, ValueError):
            raise ChangeError("The hotspot must be given by its number.")
        if hotspot_numbers is not None and n not in hotspot_numbers:
            raise ChangeError(f"There is no hotspot {n} in the latest analysis" + (f" (hotspots: {', '.join(map(str, hotspot_numbers))})." if hotspot_numbers else "."))
        target = {"hotspot": n}
    elif "feature_ids" in t:
        ids = t["feature_ids"]
        if not isinstance(ids, list) or not ids or not all(isinstance(i, str) for i in ids):
            raise ChangeError("feature_ids must be a non-empty list of feature ids.")
        target = {"feature_ids": ids[:200]}
    else:
        if t.get("site") is not True:
            raise ChangeError("Use {\"site\": true} for the whole site.")
        target = {"site": True}
    return {"action": action, "target": target, "amount": amount}


def describe(req: dict) -> str:
    a, t, v = req["action"], req["target"], req["amount"]
    what = {"add_trees": f"Add trees {v:g} m apart", "add_shade": f"Add shade structures over {100 * v:g} % of",
            "convert_paving": f"Convert {100 * v:g} % of the paving to planting in", "reduce_parking": f"Remove {100 * v:g} % of the parking in"}[a]
    if "edge" in t:
        where = f"the {t['edge']} edge of the site ({t['depth_m']:g} m deep)"
    elif "hotspot" in t:
        where = f"hotspot {t['hotspot']}"
    elif "feature_ids" in t:
        where = f"{len(t['feature_ids'])} chosen feature(s)"
    else:
        where = "the whole site"
    joiner = " along " if a == "add_trees" and "edge" in t else " in " if a == "add_trees" else " "
    return f"{what}{joiner}{where}."


def _region(target: dict, site, design: Design, hotspots: dict | None):
    if "site" in target:
        return site
    if "edge" in target:
        minx, miny, maxx, maxy = site.bounds
        d = target["depth_m"]
        strip = {"south": box(minx - 1, miny - 1, maxx + 1, miny + d), "north": box(minx - 1, maxy - d, maxx + 1, maxy + 1),
                 "west": box(minx - 1, miny - 1, minx + d, maxy + 1), "east": box(maxx - d, miny - 1, maxx + 1, maxy + 1)}[target["edge"]]
        return site.intersection(strip)
    if "hotspot" in target:
        g = (hotspots or {}).get(target["hotspot"])
        if g is None or g.is_empty:
            raise ChangeError(f"Hotspot {target['hotspot']} has no location on the drawing (site-wide rule hotspots cannot be targeted).")
        return g.intersection(site)
    wanted = set(target["feature_ids"])
    found = [g for f, g in ((f, geo.to_local(shape(f["geometry"]), design.crs)) for f in design.fc["features"]) if f.get("id") in wanted or f["properties"].get("feature_id") in wanted]
    polys = [g for g in found if g.geom_type in POLY]
    if not polys:
        raise ChangeError("None of the chosen features is an area in this design.")
    return unary_union(polys).intersection(site)


def apply(design_fc: dict, site_wgs84, crs: str, request: dict, hotspots: dict | None = None) -> dict:
    """Apply a normalised request. `site_wgs84` is the site boundary (shapely, WGS 84), `crs` the local metric CRS,
    `hotspots` {number: local geometry} from the latest run. Returns {"features", "changes", "request", "description"}."""
    req = normalise(request, sorted(hotspots) if hotspots is not None and "hotspot" in (request.get("target") or {}) else None)
    site = geo.to_local(site_wgs84, crs)
    design = Design(copy.deepcopy(design_fc), crs)
    region = _region(req["target"], site, design, hotspots)
    if req["action"] in ("add_trees", "add_shade"):
        buildings = unary_union([g for _, g in design.features("building") if g.geom_type in POLY] or [box(0, 0, 0, 0)])
        region = region.difference(buildings) if not buildings.is_empty else region
    if region.is_empty or region.area < 1.0:
        raise ChangeError("That area is empty once buildings are left out; choose another place.")
    iid, _, _, _, unit = ACTIONS[req["action"]]
    item = catalogue()[iid]
    before = {id(f) for f in design.fc["features"]}
    qty = GENERATORS[item["generator"]](design, region, req["amount"], iid)
    if not qty:
        why = {"add_trees": "no tree fits there with that spacing and the clearance from buildings",
               "add_shade": "no shade structure fits there", "convert_paving": "there is no paving there",
               "reduce_parking": "there is no parking there"}[req["action"]]
        raise ChangeError(f"Nothing was changed: {why}.")
    for f in design.fc["features"]:
        if id(f) not in before:  # features this change added
            f["properties"]["what_if"] = req["action"]
    return {"features": design.fc, "request": req, "description": describe(req),
            "changes": [{"action": req["action"], "intervention_id": iid, "quantity": round(float(qty), 1), "unit": unit, "area_m2": round(region.area, 1)}]}
