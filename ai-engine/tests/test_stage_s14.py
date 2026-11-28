"""Stage S14: the shape model for unclassified drawing polygons. Switched off (it did not transfer from OpenStreetMap
to CAD drawings); these tests keep the pipeline honest for when it is retrained. Offline."""

import json

import numpy as np
import pytest
from shapely.geometry import box

LAT, LON = 30.12, 31.85


def _plan_bytes() -> bytes:
    """Three polygons on meaningless layers near the sample point: a 30 × 20 m block, a 2 × 2 m square inside it, a lawn."""
    def ring(x0, y0, w, h):
        d = 1 / 111320  # degrees per metre (latitude; good enough at this scale for a test)
        e = d / np.cos(np.radians(LAT))
        return [[LON + x0 * e, LAT + y0 * d], [LON + (x0 + w) * e, LAT + y0 * d], [LON + (x0 + w) * e, LAT + (y0 + h) * d], [LON + x0 * e, LAT + (y0 + h) * d], [LON + x0 * e, LAT + y0 * d]]
    feats = [{"type": "Feature", "properties": {"layer": f"L{i}"}, "geometry": {"type": "Polygon", "coordinates": [r]}}
             for i, r in enumerate([ring(0, 0, 30, 20), ring(5, 5, 2, 2), ring(60, 0, 40, 40)])]
    return json.dumps({"type": "FeatureCollection", "features": feats}).encode()


def test_switched_off_by_default_so_no_suggestion_is_made():
    from urbanova import shape_model
    from urbanova.engine import extract_plan

    assert shape_model.enabled() is False and shape_model.available() is False
    res = extract_plan("plan.geojson", _plan_bytes(), {"latitude": LAT, "longitude": LON})
    props = [f["properties"] for f in res["features"]["features"]]
    assert all(p["feature_type"] == "unclassified" and "suggestion" not in p for p in props)


class _FakeModel:
    classes_ = np.array(["building", "green_space"])

    def predict_proba(self, X):
        # Large polygons → green space 0.9; the rest → building 0.55 (below a 0.6 floor, so not shown).
        return np.array([[0.1, 0.9] if x[0] > 3.1 else [0.55, 0.45] for x in X])


def test_when_switched_on_it_only_suggests_above_the_class_threshold(monkeypatch):
    from urbanova import basis, shape_model
    from urbanova.engine import extract_plan

    real = basis.get
    monkeypatch.setattr(basis, "get", lambda k: {"value": True} if k == "shape_model.enabled" else real(k))
    monkeypatch.setattr(shape_model, "load", lambda: (_FakeModel(), {"version": "test", "class_min_probability": {"building": 0.5, "green_space": 0.82}}))
    res = extract_plan("plan.geojson", _plan_bytes(), {"latitude": LAT, "longitude": LON})
    props = [f["properties"] for f in res["features"]["features"]]
    assert all(p["feature_type"] == "unclassified" for p in props)  # a suggestion never sets the type
    sug = [p.get("suggestion") for p in props]
    assert sug[2] and sug[2]["feature_type"] == "green_space" and sug[2]["probability"] == 0.9 and sug[2]["source"] == "shape_model"
    assert sug[0] is None and sug[1] is None  # 0.55 is below the 0.6 floor (basis shape_model.min_probability)
    assert any("shape model" in n for n in res["summary"]["notes"])


def test_features_describe_outline_and_context():
    from urbanova import shape_model

    outer, inner, far = box(0, 0, 30, 20), box(5, 5, 7, 7), box(200, 0, 210, 100)
    X = shape_model.features([outer, inner, far])
    f = dict(zip(shape_model.FEATURES, X.T))
    assert X.shape == (3, len(shape_model.FEATURES))
    assert f["contains"][0] == 1 and f["inside_other"][1] == 1 and f["inside_other"][0] == 0
    assert f["rectangularity"][0] == pytest.approx(1.0) and f["elongation"][2] == pytest.approx(10.0)
    assert f["neighbours_50m"][2] == 0 and f["log_nearest_m"][2] == pytest.approx(np.log10(50.0))


def test_osm_tags_map_to_feature_types():
    import sys
    from pathlib import Path

    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
    from train_feature_classifier import label

    assert label({"building": "yes", "amenity": "parking"}) == "building"
    assert label({"amenity": "parking"}) == "parking" and label({"amenity": "parking", "parking": "multi-storey"}) is None
    assert label({"leisure": "swimming_pool"}) == "water" and label({"leisure": "park"}) == "green_space"
    assert label({"place": "square"}) == "open_space" and label({"highway": "residential"}) is None
