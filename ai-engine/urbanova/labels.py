"""Corrected shape types as anonymous training examples (stage S17). Opt-in per project (`share_corrections`, off by
default).

When a person changes the type of a polygon from a plan file in a project that opted in, one row is kept: the type
before and after, the layer name (cut to 60 characters), whether it was a circle, and the 13 shape measurements the
S14 shape model uses (urbanova/shape_model.py), computed among the other polygons of the same file. Nothing else:
no coordinates, no project, user, file or client names. `grp` is a one-way hash of project + file, so a future model
can be trained and tested by drawing (never on the drawing it is tested on) without revealing either. A later
correction of the same feature replaces its row.

These rows are the CAD data the shape model needs before it can be switched on (AI_EVALUATION.md, S14).
"""

from __future__ import annotations

import hashlib

from shapely.geometry import shape

from . import db, geo, shape_model

FEATURE_SET = "shape-features-v1"  # the 13 measurements of shape_model.FEATURES
POLY = ("Polygon", "MultiPolygon")


def _hash(*parts: str) -> str:
    return hashlib.sha256("|".join(parts).encode()).hexdigest()[:20]


def record_correction(project: dict, feature: dict, before_type: str, after_type: str) -> bool:
    """Keep one anonymous example if the project opted in and the feature is a polygon from a file. True if kept."""
    if not project.get("share_corrections") or before_type == after_type or not feature.get("file_id"):
        return False
    if (feature.get("geometry") or {}).get("type") not in POLY:
        return False
    local = geo.utm_crs_for(project["latitude"], project["longitude"])
    same_file = [f for f in db.select("features", "project_id = ? AND file_id = ? AND active = 1", [project["id"], feature["file_id"]])
                 if (f.get("geometry") or {}).get("type") in POLY]
    geoms = [geo.to_local(shape(f["geometry"]), local) for f in same_file]
    idx = next((i for i, f in enumerate(same_file) if f["id"] == feature["id"]), None)
    if idx is None:
        same_file.append(feature)
        geoms.append(geo.to_local(shape(feature["geometry"]), local))
        idx = len(geoms) - 1
    vec = shape_model.features(geoms)[idx]
    src = ((feature.get("attributes") or {}).get("source_properties") or {})
    row = {"grp": _hash(project["id"], feature["file_id"]), "feature_type_before": before_type, "feature_type_after": after_type,
           "layer": str(src.get("layer") or "")[:60] or None, "entity": src.get("dxf_entity"), "source": "user_correction",
           "features": [round(float(v), 5) for v in vec], "feature_set": FEATURE_SET, "created_at": db.now()}
    key = _hash(project["id"], feature["id"])
    old = db.select("training_labels", "label_key = ?", [key])
    if old:
        db.update("training_labels", "id", old[0]["id"], row)
    else:
        db.insert("training_labels", {"id": db.new_id("lbl"), "label_key": key, **row})
    return True


def export_rows() -> list[dict]:
    """Rows in the layout of the S14 training table (area, split, label, 13 features); split "cad" for every row."""
    out = []
    for r in db.select("training_labels", "feature_set = ?", [FEATURE_SET], order="created_at"):
        out.append({"area": f"cad_{r['grp']}", "split": "cad", "label": r["feature_type_after"],
                    **dict(zip(shape_model.FEATURES, r["features"])), "layer": r.get("layer") or "", "entity": r.get("entity") or ""})
    return out
