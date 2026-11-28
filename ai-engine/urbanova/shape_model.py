"""Feature type from shape alone, for drawing polygons whose layer name says nothing (stage S14).

A classic machine-learning model (scripts/train_feature_classifier.py) learned from OpenStreetMap polygons in Egyptian
cities how buildings, parking, green space, water and open space differ in shape and in how they sit among other
polygons. It is used only for polygons still "unclassified" after the layer/attribute rules (plans.classify), and only
as a suggestion with a probability: a person accepts or changes it on the Inputs screen. It never sets a type itself.

**Switched off** (basis `shape_model.enabled`, project owner 19 Nov 2026): on OSM polygons of the Alexandria test city
93 % of shown suggestions were right, but on the New Cairo CAD drawing with hidden layer names only 2 of 50 were. The
pipeline (scripts/train_feature_classifier.py) stays so the model can be retrained on labelled CAD drawings.

Features (one row per polygon, in metres, local UTM): size and outline (log area, log perimeter, compactness,
rectangularity, convexity, elongation, vertex count and density, holes) and context among the polygons of the same
drawing (distance to the nearest other polygon, polygons within 50 m, how many it contains, whether it lies inside
another one). Context uses only geometry, so it is computed the same way for OSM training areas and for a CAD file.
"""

from __future__ import annotations

import hashlib
import json
import logging
import math
from functools import lru_cache
from pathlib import Path

import numpy as np
from shapely.strtree import STRtree

from . import basis

log = logging.getLogger("urbanova.shape_model")
MODEL_DIR = Path(__file__).resolve().parent / "models"
MODEL_FILE = MODEL_DIR / "feature_classifier.joblib"
CARD_FILE = MODEL_DIR / "feature_classifier.json"
FEATURES = ["log_area", "log_perimeter", "compactness", "rectangularity", "convexity", "elongation", "log_vertices", "vertices_per_100m",
            "holes", "log_nearest_m", "neighbours_50m", "contains", "inside_other"]
POLY = ("Polygon", "MultiPolygon")


def _one(g) -> list[float]:
    a, p = g.area, g.length
    rect = g.minimum_rotated_rectangle
    xy = list(rect.exterior.coords) if rect.geom_type == "Polygon" else []
    sides = sorted(math.dist(xy[i], xy[i + 1]) for i in range(2)) if len(xy) >= 3 else [0.0, 0.0]
    hull = g.convex_hull.area
    polys = list(g.geoms) if g.geom_type == "MultiPolygon" else [g]
    nv = sum(len(q.exterior.coords) - 1 + sum(len(r.coords) - 1 for r in q.interiors) for q in polys)
    holes = sum(len(q.interiors) for q in polys)
    return [math.log10(max(a, 1e-6)), math.log10(max(p, 1e-6)), 4 * math.pi * a / (p * p) if p else 0.0, a / rect.area if rect.area else 0.0,
            a / hull if hull else 0.0, sides[1] / sides[0] if sides[0] > 1e-9 else 50.0, math.log10(max(nv, 1)), 100.0 * nv / p if p else 0.0, float(holes)]


def features(geoms: list) -> np.ndarray:
    """Feature rows for polygons in a metric CRS. Context is computed among `geoms` themselves (one drawing or area)."""
    if not geoms:
        return np.zeros((0, len(FEATURES)))
    tree = STRtree(geoms)
    rows = []
    for i, g in enumerate(geoms):
        base = _one(g)
        near = [j for j in tree.query(g.buffer(50.0)) if j != i]
        nearest = min((g.distance(geoms[j]) for j in near), default=50.0)
        inside = [j for j in tree.query(g, predicate="within") if j != i]
        contains = [j for j in tree.query(g, predicate="contains") if j != i]
        rows.append(base + [math.log10(max(nearest, 0.1)), float(len(near)), float(len(contains)), 1.0 if inside else 0.0])
    return np.array(rows, dtype="float64")


def file_sha256(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def integrity() -> tuple[str, str]:
    """("ok" | "fail", reason) for the model file, checked against its model card BEFORE anything is unpickled (S20 Step 2c).

    joblib/pickle runs code while loading, so a changed file must never be loaded: the card records the file's sha256 and
    the scikit-learn version it was saved with. The model is read only from the package folder (MODEL_FILE), never from
    the data folder or a path given in a request."""
    if not MODEL_FILE.exists() or not CARD_FILE.exists():
        return "fail", "The shape model is not installed (urbanova/models/feature_classifier.joblib)."
    try:
        card = json.loads(CARD_FILE.read_text(encoding="utf-8"))
        actual = file_sha256(MODEL_FILE)
    except (OSError, ValueError) as exc:
        return "fail", f"The shape model card or file cannot be read: {exc}"
    if not card.get("sha256"):
        return "fail", "The shape model card has no sha256, so the file cannot be checked; it is not loaded."
    if actual != card["sha256"]:
        return "fail", "The shape model file does not match the sha256 in its card; it is not loaded."
    import sklearn

    if card.get("sklearn_version") != sklearn.__version__:
        return "fail", f"The shape model was saved with scikit-learn {card.get('sklearn_version')}, this server has {sklearn.__version__}; retrain it."
    return "ok", f"sha256 matches the card (model {card.get('version')})"


@lru_cache(maxsize=1)
def load():
    """(model, card) or (None, reason). Loaded only after integrity() passes: right sha256 and scikit-learn version."""
    status, reason = integrity()
    if status != "ok":
        log.warning("shape model not loaded: %s", reason)
        return None, reason
    import joblib

    try:
        card = json.loads(CARD_FILE.read_text(encoding="utf-8"))
        return joblib.load(MODEL_FILE), card
    except (OSError, ValueError) as exc:  # the files changed or vanished after the check
        log.warning("shape model not loaded: %s", exc)
        return None, f"The shape model could not be read: {exc}"


def min_probability() -> float:
    return float(basis.get("shape_model.min_probability")["value"])


def suggest(geoms: list, unclassified: list[int]) -> dict[int, dict]:
    """Suggestions for the polygons at the `unclassified` indexes of `geoms` (metric CRS, all polygons of one drawing):
    {index: {"feature_type", "probability", "source", "model_version", "reason"}}, only at or above the minimum probability."""
    model, card = load()
    idx = [i for i in unclassified if geoms[i] is not None and geoms[i].geom_type in POLY and geoms[i].area > 1.0]
    if model is None or not idx:
        return {}
    polys = [g if g is not None and g.geom_type in POLY else None for g in geoms]
    keep = [i for i, g in enumerate(polys) if g is not None]
    pos = {i: k for k, i in enumerate(keep)}
    X = features([polys[i] for i in keep])
    proba = model.predict_proba(X[[pos[i] for i in idx]])
    classes = list(model.classes_)
    out = {}
    floor = min_probability()
    per_class = card.get("class_min_probability") or {}
    for i, pr in zip(idx, proba):
        k = int(np.argmax(pr))
        c_min = per_class.get(classes[k], 0.0)
        if c_min is None:
            continue  # the class never reached the target precision in cross-validation: not suggested
        if pr[k] >= max(floor, c_min):
            out[i] = {"feature_type": classes[k], "probability": round(float(pr[k]), 2), "source": "shape_model", "model_version": card["version"],
                      "reason": f"Shape model ({card['version']}, trained on OpenStreetMap polygons in Egyptian cities): "
                                f"{round(100 * float(pr[k]))} % from size, outline and neighbours. Check it on the map."}
    return out


def enabled() -> bool:
    """The switch (basis shape_model.enabled). Off since S14: the OSM-trained model did not transfer to CAD drawings."""
    r = basis.get("shape_model.enabled")
    return bool(r and r["value"])


def available() -> bool:
    return enabled() and load()[0] is not None

