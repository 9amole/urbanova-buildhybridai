"""Stage S17: CAD layer conventions, circles as trees, and opt-in correction labels. Offline."""

import json

import pytest

from conftest import make_project, upload


@pytest.mark.parametrize("layer, want", [
    ("C-PROP", "site_boundary"), ("A-BLDG", "building"), ("C-ROAD-CURB", "road"), ("C-PKNG-STALL", "parking"), ("L-PLNT-TREE", "tree"),
    ("L-PLNT-SHRB", "green_space"), ("L-HARD", "open_space"), ("L-WATR", "water"),
    ("مباني", "building"), ("المبانى", "building"), ("شارع رئيسي", "road"), ("مواقف سيارات", "parking"), ("أشجار", "tree"),
    ("مسطحات خضراء", "green_space"), ("بلاط", "open_space"), ("حمام سباحة", "water"), ("حدود الموقع", "site_boundary"), ("برجولة", "shade_structure"),
])
def test_cad_and_arabic_layer_names(layer, want):
    from urbanova import plans

    assert plans.classify({}, layer)[0] == want


@pytest.mark.parametrize("layer", ["ORCHARD-NOTES", "TITLE-BLOCK", "A-GRID", "DIMENSIONS", "ANNOTATION", "نصوص", "0"])
def test_no_type_is_guessed_for_drawing_furniture_or_inside_words(layer):
    from urbanova import plans

    assert plans.classify({}, layer)[0] == "unclassified"


def test_a_circle_on_an_unknown_layer_becomes_a_tree_to_review():
    from urbanova import plans

    ftype, source, conf = plans.classify({"layer": "0", "dxf_entity": "CIRCLE", "radius_m": 3.0}, "0")
    assert ftype == "tree" and conf == "low" and "circle" in source
    assert plans.classify({"layer": "0", "dxf_entity": "CIRCLE", "radius_m": 25.0}, "0")[0] == "unclassified"  # a roundabout, not a tree
    assert plans.classify({"layer": "WATER_POOL", "dxf_entity": "CIRCLE", "radius_m": 3.0}, "WATER_POOL")[0] == "water"  # the layer wins
    rec = plans._feature_record("p", "f", __import__("shapely.geometry", fromlist=["Point"]).Point(31.85, 30.12).buffer(0.00003),
                                {"layer": "0", "dxf_entity": "CIRCLE", "radius_m": 3.0}, "CIRCLE 1A", "0")
    assert rec["feature_type"] == "tree" and rec["review_status"] == "needs_review"
    assert rec["attributes"]["canopy_radius_m"] == 3.0 and rec["attributes"]["canopy_source"] == "radius of the drawn circle"


def test_new_cairo_tree_circles_are_found_with_hidden_layers(tmp_path):
    import ezdxf
    from conftest import ROOT
    from urbanova import plans

    doc = ezdxf.readfile(ROOT / "case_studies" / "new_cairo_nc01" / "nc01_baseline_plan.dxf")
    circles = sum(1 for e in doc.modelspace() if e.dxftype() == "CIRCLE")
    for e in doc.modelspace():
        e.dxf.layer = "0"
    doc.saveas(tmp_path / "hidden.dxf")
    items, _, _, _ = plans.parse_dxf(str(tmp_path / "hidden.dxf"), "EPSG:32636")
    got = [plans.classify(p, layer)[0] for _, p, _, layer in items]
    assert circles == 10 and got.count("tree") == 10


def _plan_project(client, auth, share: bool):
    pid = make_project(client, auth)
    r = upload(client, auth, pid, "sample_plan_baseline.geojson", "urban_plan")
    assert r.status_code == 201, r.text
    if share:
        assert client.patch(f"/api/v1/projects/{pid}", headers=auth, json={"share_corrections": True}).status_code == 200
    feats = client.get(f"/api/v1/projects/{pid}/features", headers=auth).json()
    feats = feats.get("features", feats) if isinstance(feats, dict) else feats
    poly = next(f for f in feats if (f.get("geometry") or {}).get("type") == "Polygon" and f["feature_type"] != "site_boundary")
    return pid, poly


def _labels():
    from urbanova import db

    return db.select("training_labels")


def test_corrections_are_not_kept_unless_the_project_opted_in(client, auth):
    before = len(_labels())
    pid, f = _plan_project(client, auth, share=False)
    new = "open_space" if f["feature_type"] != "open_space" else "green_space"
    r = client.patch(f"/api/v1/features/{f['id']}", headers=auth, json={"feature_type": new})
    assert r.status_code == 200, r.text
    assert len(_labels()) == before
    assert client.get(f"/api/v1/projects/{pid}", headers=auth).json()["project"]["share_corrections"] is False


def test_an_opted_in_correction_keeps_one_anonymous_row(client, auth):
    from urbanova import shape_model

    pid, f = _plan_project(client, auth, share=True)
    before = len(_labels())
    for new in ("open_space", "green_space"):  # correcting twice keeps one row: the latest type
        r = client.patch(f"/api/v1/features/{f['id']}", headers=auth, json={"feature_type": new})
        assert r.status_code == 200, r.text
    rows = _labels()
    assert len(rows) == before + 1
    row = rows[-1]
    assert row["feature_type_after"] == "green_space" and row["source"] == "user_correction" and len(row["features"]) == len(shape_model.FEATURES)
    blob = json.dumps(row)
    for secret in (pid, f["id"], f["file_id"], "coordinates", "31.8", "30.1"):
        assert secret not in blob  # no ids, no coordinates


def test_export_matches_the_training_table_layout(client, auth, tmp_path):
    import csv
    import gzip
    import subprocess
    import sys

    from conftest import ROOT
    from urbanova import labels, shape_model

    _, f = _plan_project(client, auth, share=True)
    client.patch(f"/api/v1/features/{f['id']}", headers=auth, json={"feature_type": "parking" if f["feature_type"] != "parking" else "open_space"})
    rows = labels.export_rows()
    assert rows and set(["area", "split", "label"] + shape_model.FEATURES) <= set(rows[-1]) and rows[-1]["split"] == "cad"
    with gzip.open(ROOT / "validation" / "feature_classifier_table.csv.gz", "rt", encoding="utf-8") as fh:
        osm_cols = next(csv.reader(fh))
    assert osm_cols == ["area", "split", "label"] + shape_model.FEATURES
