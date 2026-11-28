"""Stage S19: real-site case study from open data. Offline checks of the agreement test and of turning OSM into a design."""

import sys
from pathlib import Path

import numpy as np
import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import case_study_real_site as cs  # noqa: E402


def _grid(n=30, seed=1):
    rng = np.random.default_rng(seed)
    return 40 + rng.normal(0, 0.5, (n, n))


def test_a_hot_patch_inside_the_hotspots_is_found_and_is_significant():
    lst = _grid()
    hot = np.zeros(lst.shape, bool)
    hot[5:12, 5:12] = True
    lst[hot] += 3  # the ground really is hotter where the engine flags hotspots
    r = cs.hotspot_lst_agreement(lst, hot, np.ones(lst.shape, bool), n_shifts=200)
    assert r["auc"] > 0.95 and r["difference_c"] > 2
    assert r["shift_test"]["p_value"] < 0.05


def test_a_mask_unrelated_to_the_heat_is_not_significant():
    lst = _grid()
    lst[20:28, 20:28] += 3  # a hot area elsewhere
    hot = np.zeros(lst.shape, bool)
    hot[3:9, 3:9] = True
    r = cs.hotspot_lst_agreement(lst, hot, np.ones(lst.shape, bool), n_shifts=200)
    assert r["auc"] < 0.7 and r["shift_test"]["p_value"] > 0.05


def test_buildings_are_left_out_and_tiny_masks_are_refused():
    lst = _grid()
    hot = np.zeros(lst.shape, bool)
    hot[0, 0] = True
    assert cs.hotspot_lst_agreement(lst, hot, np.ones(lst.shape, bool))["auc"] is None
    hot[5:12, 5:12] = True
    open_ground = np.ones(lst.shape, bool)
    open_ground[5:12, 5:12] = False  # every hotspot pixel is a roof
    assert cs.hotspot_lst_agreement(lst, hot, open_ground)["auc"] is None


def test_removing_a_site_wide_gradient_recovers_a_local_hot_patch():
    lst = _grid()
    cols = np.indices(lst.shape)[1]
    hot = np.zeros(lst.shape, bool)
    hot[10:20, 2:8] = True
    lst = lst + 0.6 * cols  # a strong west-east gradient (like the Nile), cooler where the hotspots are
    lst[hot] += 2
    ok = np.ones(lst.shape, bool)
    assert cs.hotspot_lst_agreement(lst, hot, ok, n_shifts=100)["auc"] < 0.5
    assert cs.hotspot_lst_agreement(cs.detrend(lst, ok), hot, ok, n_shifts=100)["auc"] > 0.9


def test_auc_counts_ties_as_half():
    assert cs.auc(np.array([1.0, 1.0]), np.array([1.0, 1.0])) == pytest.approx(0.5)
    assert cs.auc(np.array([3.0]), np.array([1.0, 2.0])) == 1.0


def test_road_widths_and_heights_from_osm_tags():
    assert cs.road_width_m({"highway": "primary"}) == 20
    assert cs.road_width_m({"highway": "residential", "width": "11 m"}) == 11
    assert cs.road_width_m({"highway": "proposed"}) is None
    assert cs.height_from_tags({"height": "21"}) == (21.0, "osm_height")
    assert cs.height_from_tags({"building:levels": "5"})[1] == "osm_levels"
    assert cs.height_from_tags({}) == (None, "default")


def test_osm_elements_become_a_design_clipped_to_the_site():
    site, local = cs.site_box(30.05, 31.40, 100)
    lon, lat = 31.40, 30.05
    d = 0.0002
    body = {"elements": [
        {"type": "way", "id": 1, "tags": {"building": "yes", "building:levels": "3"},
         "geometry": [{"lon": lon - d, "lat": lat - d}, {"lon": lon + d, "lat": lat - d}, {"lon": lon + d, "lat": lat + d}, {"lon": lon - d, "lat": lat + d}, {"lon": lon - d, "lat": lat - d}]},
        {"type": "way", "id": 2, "tags": {"highway": "residential"}, "geometry": [{"lon": lon - 0.01, "lat": lat - 0.0006}, {"lon": lon + 0.01, "lat": lat - 0.0006}]},
        {"type": "node", "id": 3, "lon": lon + 0.0005, "lat": lat + 0.0005, "tags": {"natural": "tree"}},
    ]}
    fc, s = cs.build_design(body, site, local)
    types = [f["properties"]["feature_type"] for f in fc["features"]]
    assert types.count("building") == 1 and "road" in types and "tree" in types
    b = next(f for f in fc["features"] if f["properties"]["feature_type"] == "building")
    assert b["properties"]["height_m"] == pytest.approx(3 * cs.FLOOR_M) and b["properties"]["height_source"] == "osm_levels"
    # the road is cut to the 200 m site: about 200 m long × 8 m wide, not 2 km
    assert 1200 < s["hard_surface_m2"] <= 1700
    # Microsoft footprints: one duplicates the OSM building (skipped), one is new (added with the default height)
    from shapely.geometry import box as _box
    dup = _box(lon - d, lat - d, lon + d, lat + d)
    new = _box(lon + 0.0004, lat - 0.0008, lon + 0.0006, lat - 0.0007)
    fc2, s3 = cs.build_design(body, site, local, extra_footprints=[dup, new])
    assert s3["buildings_added_from_microsoft"] == 1
    assert [f["properties"]["feature_type"] for f in fc2["features"]].count("building") == 2
    forced, s2 = cs.build_design(body, site, local, default_floors=8)
    assert next(f for f in forced["features"] if f["properties"]["feature_type"] == "building")["properties"]["height_m"] == pytest.approx(8 * cs.FLOOR_M)
