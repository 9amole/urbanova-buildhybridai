"""Train the S14 shape model: feature type of a drawing polygon from its shape and neighbours.

Data: OpenStreetMap polygons (closed ways) in Egyptian urban areas, fetched through the product's own Overpass provider
(cached, ODbL; attribution "© OpenStreetMap contributors"). Labels come from OSM tags mapped to URBANOVA feature types:
building, parking, green_space, water, open_space. Roads are lines in OSM, so they are not learned.

Split by city, never by polygon (neighbouring polygons are alike, so a random split would leak):
  * training and model selection: Greater Cairo areas (downtown, Heliopolis, Nasr City, Dokki, New Cairo, Rehab,
    6th of October, Sheikh Zayed), with grouped cross-validation where each fold holds out whole areas;
  * test, used once at the end: Alexandria areas.
Models compared: majority class, a depth-3 decision tree (readable rules), random forest and histogram gradient
boosting, each with class weights for the imbalance (buildings dominate). The best by grouped-CV macro-F1 is saved.

    python scripts/train_feature_classifier.py fetch   → OSM snapshot (data/training/osm/*.json, gitignored) + features table
    python scripts/train_feature_classifier.py train   → urbanova/models/feature_classifier.joblib + .json (model card)
                                                         + validation/feature_classifier_eval.json
"""

from __future__ import annotations

import gzip
import hashlib
import io
import json
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from shapely.geometry import Polygon  # noqa: E402

from urbanova import geo, shape_model  # noqa: E402
from urbanova.providers.base import http_json  # noqa: E402
from urbanova.providers.osm import OVERPASS_URL  # noqa: E402

SEED = 0
TARGET_PRECISION = 0.8  # a shown suggestion should be right at least this often (chosen on cross-validation, checked on the test city)
HALF_KM = 0.75  # default: a 1.5 km square; the areas added for rarer classes are 2.5 km squares (fourth value)
AREAS = {  # name: (lat, lon, split[, half side km])
    "cairo_downtown": (30.0475, 31.2400, "train"), "heliopolis": (30.0900, 31.3250, "train"), "nasr_city": (30.0600, 31.3400, "train"),
    "dokki_mohandessin": (30.0480, 31.2050, "train"), "new_cairo_5th": (30.0200, 31.4700, "train"), "rehab": (30.0620, 31.4920, "train"),
    "october_6th": (29.9650, 30.9300, "train"), "sheikh_zayed": (30.0400, 30.9850, "train"),
    "alex_smouha": (31.2050, 29.9450, "test"), "alex_gleem": (31.2420, 29.9650, "test"), "alex_miami": (31.2680, 30.0050, "test"),
    # Compounds, new cities and clubs, where parking, pools and plazas are mapped more often.
    "madinaty": (30.1000, 31.6400, "train", 1.25), "katameya_heights": (29.9950, 31.4150, "train", 1.25), "maadi": (29.9600, 31.2600, "train", 1.25),
    "zamalek": (30.0620, 31.2200, "train", 1.25), "new_cairo_mivida": (30.0050, 31.5300, "train", 1.25), "sheraton_airport": (30.1050, 31.3800, "train", 1.25),
    "october_dreamland": (29.9500, 31.0150, "train", 1.25), "nasr_city_stadium": (30.0700, 31.3150, "train", 1.25),
    "alex_san_stefano": (31.2450, 29.9700, "test", 1.25), "alex_sidi_gaber": (31.2200, 29.9400, "test", 1.25), "alex_montaza": (31.2850, 30.0150, "test", 1.25),
    "alex_agami": (31.0950, 29.7700, "test", 1.25), "alex_downtown": (31.1980, 29.8990, "test", 1.25),
}
SNAP = ROOT / "data" / "training" / "osm"
TABLE = ROOT / "validation" / "feature_classifier_table.csv.gz"
# Learned classes. Tried and dropped (S14, 19 Nov 2026): parking and water (F1 about 0.05 on Alexandria: shape alone does not
# separate them, and the false positives would mislead reviewers) and open space (too few mapped squares to learn or test).
CLASSES = ["building", "green_space"]
FETCHED_CLASSES = ["building", "parking", "green_space", "water", "open_space"]
GREEN = {"leisure": {"park", "garden", "pitch", "playground", "recreation_ground", "golf_course"},
         "landuse": {"grass", "meadow", "recreation_ground", "village_green", "forest", "orchard"},
         "natural": {"scrub", "grassland", "wood"}}


def label(tags: dict) -> str | None:
    if tags.get("building") not in (None, "no"):
        return "building"
    if tags.get("amenity") == "parking" and tags.get("parking") not in ("multi-storey", "underground"):
        return "parking"
    if tags.get("natural") == "water" or "water" in tags or tags.get("leisure") == "swimming_pool":
        return "water"
    if tags.get("place") == "square" or (tags.get("highway") == "pedestrian" and tags.get("area") == "yes"):
        return "open_space"
    if any(tags.get(k) in v for k, v in GREEN.items()):
        return "green_space"
    return None


def _query(lat: float, lon: float, half_km: float = HALF_KM) -> str:
    d_lat, d_lon = half_km / 111.32, half_km / (111.32 * np.cos(np.radians(lat)))
    b = f"({lat - d_lat:.6f},{lon - d_lon:.6f},{lat + d_lat:.6f},{lon + d_lon:.6f})"
    return ("[out:json][timeout:120];("
            f'way["building"]{b};way["amenity"="parking"]{b};way["natural"="water"]{b};way["water"]{b};way["leisure"]{b};'
            f'way["landuse"~"grass|meadow|recreation_ground|village_green|forest|orchard"]{b};way["natural"~"scrub|grassland|wood"]{b};'
            f'way["place"="square"]{b};way["highway"="pedestrian"]["area"="yes"]{b};'
            ");out geom tags;")


def fetch() -> None:
    SNAP.mkdir(parents=True, exist_ok=True)
    rows = []
    for name, spec in AREAS.items():
        lat, lon, split = spec[:3]
        path = SNAP / f"{name}.json"
        if not path.exists():
            q = _query(lat, lon, spec[3] if len(spec) > 3 else HALF_KM)
            for attempt in range(4):  # the public server is often busy (HTTP 429/502/504): wait and try again
                try:
                    body, _ = http_json("osm_overpass", "POST", OVERPASS_URL, data={"data": q}, cache=True, cache_params={"q": q})
                    break
                except Exception as exc:
                    if attempt == 3:
                        raise
                    print(f"{name}: {exc}; retrying in {60 * (attempt + 1)} s")
                    time.sleep(60 * (attempt + 1))
            path.write_text(json.dumps(body), encoding="utf-8")
            time.sleep(5)  # be polite to the public Overpass server
        body = json.loads(path.read_text(encoding="utf-8"))
        crs = geo.utm_crs_for(lat, lon)
        geoms, labels = [], []
        for el in body.get("elements", []):
            pts = [(p["lon"], p["lat"]) for p in el.get("geometry") or []]
            if el.get("type") != "way" or len(pts) < 4 or pts[0] != pts[-1]:
                continue
            g = Polygon(pts)
            if not g.is_valid:
                g = g.buffer(0)
            if g.is_empty or g.geom_type not in ("Polygon", "MultiPolygon"):
                continue
            g = geo.to_local(g, crs)
            if g.area < 2.0:
                continue
            geoms.append(g)
            labels.append(label(el.get("tags") or {}))
        X = shape_model.features(geoms)  # context among every polygon of the area, labelled or not
        for x, y in zip(X, labels):
            if y:
                rows.append([name, split, y] + [round(float(v), 5) for v in x])
        print(f"{name:<18} {split:<5} polygons {len(geoms):>6}  labelled {sum(1 for y in labels if y):>6}")
    TABLE.parent.mkdir(parents=True, exist_ok=True)
    with gzip.open(TABLE, "wt", encoding="utf-8", newline="") as fh:
        fh.write(",".join(["area", "split", "label"] + shape_model.FEATURES) + "\n")
        for r in rows:
            fh.write(",".join(map(str, r)) + "\n")
    print(f"Wrote {TABLE.relative_to(ROOT)} ({len(rows)} rows)")


def _load():
    import csv

    with gzip.open(TABLE, "rt", encoding="utf-8") as fh:
        rows = list(csv.DictReader(fh))
    rows = [r for r in rows if r["label"] in CLASSES]
    X = np.array([[float(r[f]) for f in shape_model.FEATURES] for r in rows])
    y = np.array([r["label"] for r in rows])
    return X, y, np.array([r["area"] for r in rows]), np.array([r["split"] for r in rows])


def _dropped_counts() -> dict:
    import csv

    with gzip.open(TABLE, "rt", encoding="utf-8") as fh:
        rows = [(r["split"], r["label"]) for r in csv.DictReader(fh) if r["label"] not in CLASSES]
    return {c: {s: sum(1 for x in rows if x == (s, c)) for s in ("train", "test")} for c in FETCHED_CLASSES if c not in CLASSES}


def _models():
    from sklearn.dummy import DummyClassifier
    from sklearn.ensemble import HistGradientBoostingClassifier, RandomForestClassifier
    from sklearn.tree import DecisionTreeClassifier

    return {"majority_class": DummyClassifier(strategy="most_frequent"),
            "decision_tree_depth3": DecisionTreeClassifier(max_depth=3, class_weight="balanced", random_state=SEED),
            "random_forest": RandomForestClassifier(n_estimators=100, max_depth=14, min_samples_leaf=3, class_weight="balanced", n_jobs=-1, random_state=SEED),
            "gradient_boosting": HistGradientBoostingClassifier(max_iter=300, learning_rate=0.08, class_weight="balanced", random_state=SEED)}


def train() -> None:
    import joblib
    import sklearn
    from sklearn.base import clone
    from sklearn.metrics import classification_report, confusion_matrix, f1_score
    from sklearn.model_selection import GroupKFold

    X, y, area, split = _load()
    tr, te = split == "train", split == "test"
    counts = {s: {c: int(((split == s) & (y == c)).sum()) for c in CLASSES} for s in ("train", "test")}
    dropped = _dropped_counts()
    cv = GroupKFold(n_splits=4)
    scores = {}
    for name, m in _models().items():
        f = []
        for a, b in cv.split(X[tr], y[tr], area[tr]):
            mm = clone(m).fit(X[tr][a], y[tr][a])
            f.append(f1_score(y[tr][b], mm.predict(X[tr][b]), average="macro", labels=CLASSES, zero_division=0))
        scores[name] = round(float(np.mean(f)), 3)
        print(f"grouped CV macro-F1 {name:<22} {scores[name]}")
    best = max((n for n in scores if n != "majority_class"), key=lambda n: scores[n])
    # Per-class minimum probability from out-of-fold predictions on the training cities (never from the test city).
    oof = np.zeros((int(tr.sum()), len(CLASSES)))
    for a, b in cv.split(X[tr], y[tr], area[tr]):
        mm = clone(_models()[best]).fit(X[tr][a], y[tr][a])
        oof[b] = mm.predict_proba(X[tr][b])[:, [list(mm.classes_).index(c) for c in CLASSES]]
    class_min = {}
    for k, c in enumerate(CLASSES):
        top = oof.argmax(axis=1) == k
        class_min[c] = None
        for thr in np.arange(0.5, 0.99, 0.02):
            sel = top & (oof[:, k] >= thr)
            if sel.sum() >= 20 and (y[tr][sel] == c).mean() >= TARGET_PRECISION:
                class_min[c] = round(float(thr), 2)
                break
    print("per-class minimum probability (CV):", class_min)
    final = {n: clone(m).fit(X[tr], y[tr]) for n, m in _models().items()}
    test = {}
    for n, m in final.items():
        p = m.predict(X[te])
        test[n] = round(float(f1_score(y[te], p, average="macro", labels=CLASSES, zero_division=0)), 3)
    model = final[best]
    pred, proba = model.predict(X[te]), model.predict_proba(X[te])
    floor = shape_model.min_probability()
    order = [list(model.classes_).index(c) for c in CLASSES]
    pmax, pcls = proba[:, order].max(axis=1), np.array(CLASSES)[proba[:, order].argmax(axis=1)]
    thr = np.array([max(floor, class_min[c]) if class_min[c] is not None else 2.0 for c in pcls])
    shown = pmax >= thr
    rep = classification_report(y[te], pred, labels=CLASSES, output_dict=True, zero_division=0)
    cm = confusion_matrix(y[te], pred, labels=CLASSES).tolist()
    buf = io.BytesIO()
    joblib.dump(model, buf, compress=3)
    blob = buf.getvalue()
    snap_hash = hashlib.sha256(b"".join((SNAP / f"{a}.json").read_bytes() for a in AREAS if (SNAP / f"{a}.json").exists())).hexdigest()[:16]
    version = f"shape-{datetime.now(timezone.utc).strftime('%Y%m%d')}-{best}"
    # sha256 of the exact bytes written below: shape_model.load() refuses a file that does not match it (S20 Step 2c)
    card = {"version": version, "model": best, "sha256": hashlib.sha256(blob).hexdigest(), "class_min_probability": class_min,
            "sklearn_version": sklearn.__version__, "seed": SEED, "features": shape_model.FEATURES, "classes": CLASSES,
            "trained_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
            "data": {"source": "OpenStreetMap via Overpass (ODbL, © OpenStreetMap contributors)", "snapshot_sha256_16": snap_hash,
                     "areas": {k: {"split": v[2], "side_km": 2 * (v[3] if len(v) > 3 else HALF_KM)} for k, v in AREAS.items()}, "counts": counts,
                     "table": str(TABLE.relative_to(ROOT)).replace("\\", "/")},
            "selection": {"method": "GroupKFold(4) by area on the training cities, macro-F1", "cv_macro_f1": scores},
            "test_alexandria": {"macro_f1_by_model": test, "per_class": {c: {k: round(rep[c][k], 3) for k in ("precision", "recall", "f1-score", "support")} for c in CLASSES},
                                "confusion_matrix": {"labels": CLASSES, "rows_true_cols_pred": cm},
                                "at_min_probability": {"min_probability": floor, "class_min_probability": class_min, "target_precision": TARGET_PRECISION,
                                                       "share_shown": round(float(shown.mean()), 3),
                                                       "accuracy_when_shown": round(float((pred[shown] == y[te][shown]).mean()), 3) if shown.any() else None,
                                                       "precision_when_shown_by_class": {c: (round(float((y[te][shown & (pred == c)] == c).mean()), 3) if (shown & (pred == c)).any() else None) for c in CLASSES},
                                                       "majority_class_accuracy": round(float((y[te] == "building").mean()), 3)}},
            "classes_not_learned": {"counts_train_test": dropped,
                                    "reason": "Parking and water: F1 about 0.05 on the Alexandria test in a 4-class model (shape alone does not separate them; many buildings were called parking). Open space: too few mapped squares. Left to layer names, attributes and the reviewer."},
            "limits": ["Learned from OpenStreetMap polygons, not from CAD drawings: CAD outlines (plots, hatches, detailed edges) differ, so accuracy on drawings is lower than on the test city.",
                       "Roads (lines in OSM) and open space (too few mapped squares) are not learned.", "Egyptian cities only.", "Suggestions only: a person accepts or changes the type."]}
    shape_model.MODEL_DIR.mkdir(exist_ok=True)
    shape_model.MODEL_FILE.write_bytes(blob)
    shape_model.CARD_FILE.write_text(json.dumps(card, indent=1), encoding="utf-8")
    (ROOT / "validation" / "feature_classifier_eval.json").write_text(json.dumps({"card": card}, indent=1), encoding="utf-8")
    print(card["test_alexandria"]["at_min_probability"])
    print(f"best {best}: test macro-F1 {test[best]} | shown {card['test_alexandria']['at_min_probability']} | model {len(blob) // 1024} KB")


def check() -> None:
    """The saved model on the New Cairo case-study DXF drawings with their layer names hidden: every polygon is treated
    as unclassified (as for a drawing with meaningless layers), and each shown suggestion is compared with the type the
    layer name gives. Polygons of types the model does not learn count as wrong when they receive a suggestion."""
    from collections import Counter

    from urbanova import plans

    shape_model.load.cache_clear()
    res = {}
    for name in ("nc01_baseline_plan.dxf", "nc01_alternative_full.dxf"):
        items, _, _, _ = plans.parse_dxf(str(ROOT / "case_studies" / "new_cairo_nc01" / name), "EPSG:32636")
        geoms = [g if g.geom_type in ("Polygon", "MultiPolygon") else None for g, _, _, _ in items]
        truth = [plans.classify(p, layer)[0] for _, p, _, layer in items]
        idx = [i for i, g in enumerate(geoms) if g is not None and truth[i] != "site_boundary"]
        sug = shape_model.suggest(geoms, idx)
        shown = [(truth[i], s["feature_type"]) for i, s in sug.items()]
        res[name] = {"polygons": len(idx), "by_true_type": dict(Counter(truth[i] for i in idx)), "suggestions_shown": len(shown),
                     "correct": sum(1 for a, b in shown if a == b), "pairs_true_suggested": dict(Counter(f"{a} -> {b}" for a, b in shown)),
                     "learned_types_covered": {c: f"{sum(1 for i in sug if truth[i] == c)} of {sum(1 for i in idx if truth[i] == c)}" for c in CLASSES}}
        print(name, json.dumps(res[name]))
    out = ROOT / "validation" / "feature_classifier_eval.json"
    data = json.loads(out.read_text(encoding="utf-8"))
    data["drawing_check"] = {"what": "New Cairo NC-01 case-study DXF drawings (constructed for this project, not a client drawing), layer names hidden",
                             "results": res}
    out.write_text(json.dumps(data, indent=1), encoding="utf-8")


if __name__ == "__main__":
    {"fetch": fetch, "train": train, "check": check}[sys.argv[1] if len(sys.argv) > 1 else "train"]()
