"""S19: real-site case study from open data. Does the engine flag hotspots where the ground is really hot?

Two existing Egyptian neighbourhoods are taken as "the design", built only from open data:
OpenStreetMap buildings (with height or levels where mapped), green space, car parks, road lines widened by road class
into hard surface, and mapped trees. The full engine runs on them (site context, satellite surface heat with the S7 30 m
downscaling, shade, heat stress, hotspots), exactly as the product does. Then the engine's H1/H3 hotspots are compared
with observed Landsat land surface temperature on open ground (buildings excluded, because hot roofs are not hotspots):
median LST inside vs outside the hotspots, AUC (chance a hotspot pixel is hotter than a non-hotspot pixel) and a spatial
shift test (the hotspot mask moved around the site, so neighbouring-pixel similarity cannot fake agreement).

This is not a pilot: no users, no client, no planning conditions or prices for these plots. Landsat thermal is ~100 m
(delivered at 30 m), taken around 10:30, and measures the surface, not the felt heat (UTCI) the hotspots are built on.

Run (needs internet: Overpass and Planetary Computer):
    .venv/Scripts/python scripts/case_study_real_site.py [--survey] [--site garden_city|new_cairo]
Writes case_studies/real_sites/<site>/ (inputs, results, map) and validation/real_site_check.json. With --footprints osm_ms, Microsoft
Global ML Building Footprints fill in buildings missing from OSM: case_studies/real_sites/<site>_osm_ms/ and validation/real_site_check_osm_ms.json.
"""

from __future__ import annotations

import json
import shutil
import statistics
import sys
import tempfile
import time
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))

from shapely.geometry import LineString, Point, Polygon, box, mapping, shape  # noqa: E402
from shapely.ops import unary_union  # noqa: E402

from urbanova import basis, geo, recording  # noqa: E402
from urbanova.providers.base import http_json  # noqa: E402

OUT = ROOT / "case_studies" / "real_sites"
OVERPASS_URL = "https://overpass-api.de/api/interpreter"
FLOOR_M = 3.2
SITES = {
    "garden_city": {"label": "Garden City, Cairo (old, dense, tree-lined streets)", "latitude": 30.0370, "longitude": 31.2320},
    "new_cairo": {"label": "Al Rehab City centre, New Cairo (wide roads, car parks, little shade)", "latitude": 30.0600, "longitude": 31.4920},
}
SURVEY = [("new_cairo_festival", 30.0285, 31.4085), ("new_cairo_90th", 30.0270, 31.4700), ("rehab_centre", 30.0600, 31.4920),
          ("nasr_city_akkad", 30.0560, 31.3400), ("heliopolis_korba", 30.0910, 31.3230)]


# Footprint source: "osm" (OpenStreetMap only) or "osm_ms" (plus Microsoft Global ML Building Footprints where OSM has none).
VARIANT = {"footprints": "osm"}


def site_dir(key: str) -> Path:
    return OUT / (key if VARIANT["footprints"] == "osm" else f"{key}_osm_ms")


def result_path() -> Path:
    return ROOT / "validation" / ("real_site_check.json" if VARIANT["footprints"] == "osm" else "real_site_check_osm_ms.json")


def read_json(path: Path, what: str):
    """Read a JSON file the script needs; a missing or unreadable file stops the run with a clear message."""
    try:
        return json.loads(Path(path).read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise SystemExit(f"Missing {what}: {path}. Run the full case study first (without --recheck).")
    except (OSError, ValueError) as exc:
        raise SystemExit(f"Could not read {what} at {path}: {exc}")


def read_raster(path: Path) -> tuple[np.ndarray, object, str, object]:
    """(values with no-data as NaN, transform, CRS, bounds) of band 1; a missing or corrupt file stops the run."""
    import rasterio
    from rasterio.errors import RasterioIOError

    try:
        with rasterio.open(path) as r:
            arr = r.read(1).astype(float)
            if r.nodata is not None:
                arr[arr == r.nodata] = np.nan
            return arr, r.transform, r.crs.to_string(), r.bounds
    except RasterioIOError as exc:
        raise SystemExit(f"Could not read the raster {path}: {exc}")


def extra_footprints(key: str) -> list | None:
    """Microsoft footprints kept for the site (case_studies/real_sites/<site>/microsoft_buildings.geojson), in the osm_ms variant."""
    if VARIANT["footprints"] != "osm_ms":
        return None
    fc = read_json(OUT / key / "microsoft_buildings.geojson", "Microsoft footprints for this site")
    return [shape(f["geometry"]) for f in fc["features"]]


# ------------------------------------------------------------------ open data → design
def setting(key: str):
    return basis.get("real_site.open_data")["value"][key]


def road_width_m(tags: dict) -> float | None:
    """Hard-surface width for an OSM highway line: the mapped width when given, else the class default; None = not a surface."""
    widths = setting("road_width_m")
    hw = tags.get("highway")
    if hw not in widths:
        return None
    try:
        w = float(str(tags.get("width", "")).replace("m", "").strip())
        if 1 <= w <= 80:
            return w
    except ValueError:
        pass
    return float(widths[hw])


def height_from_tags(tags: dict) -> tuple[float | None, str]:
    for key in ("height", "building:height"):
        try:
            h = float(str(tags.get(key, "")).replace("m", "").strip())
            if 2 <= h <= 300:
                return h, "osm_height"
        except ValueError:
            pass
    try:
        lv = float(tags.get("building:levels", ""))
        if 1 <= lv <= 80:
            return lv * FLOOR_M + (FLOOR_M if tags.get("roof:levels") else 0), "osm_levels"
    except ValueError:
        pass
    return None, "default"


def _query(bbox) -> str:
    s, w, n, e = bbox
    b = f"({s:.6f},{w:.6f},{n:.6f},{e:.6f})"
    return ("[out:json][timeout:90];("
            f'way["building"]{b};way["highway"]{b};way["amenity"="parking"]{b};node["natural"="tree"]{b};way["natural"="tree_row"]{b};'
            f'way["leisure"~"park|garden|pitch|playground"]{b};way["landuse"~"grass|forest|meadow|recreation_ground|village_green"]{b};'
            f'way["natural"~"wood|scrub|grassland"]{b};'
            ");out geom tags;")


def fetch_osm(site_wgs84) -> dict:
    minx, miny, maxx, maxy = site_wgs84.buffer(0.0005).bounds
    q = _query((miny, minx, maxy, maxx))
    body, meta = http_json("osm_overpass", "POST", OVERPASS_URL, data={"data": q}, cache=True, cache_params={"q": q})
    return body


def build_design(body: dict, site_wgs84, local: str, default_floors: float | None = None, extra_footprints: list | None = None) -> tuple[dict, dict]:
    """OSM elements → engine design features (WGS 84), clipped to the site. Returns (feature collection, summary).

    extra_footprints: building polygons (WGS 84) from another source (Microsoft Global ML Building Footprints). One is
    added only when less than 30 % of it overlaps an OSM building, so OSM (which may carry a height) wins."""
    site_l = geo.to_local(site_wgs84, local)
    tree = setting("tree")
    buildings, roads, parking, green, trees = [], [], [], [], []
    for el in body.get("elements", []):
        tags = el.get("tags") or {}
        if el.get("type") == "node" and tags.get("natural") == "tree":
            p = geo.to_local(Point(el["lon"], el["lat"]), local)
            if site_l.contains(p):
                trees.append(p)
            continue
        if el.get("type") != "way" or not el.get("geometry"):
            continue
        ll = [(pt["lon"], pt["lat"]) for pt in el["geometry"]]
        closed = len(ll) >= 4 and ll[0] == ll[-1]
        g = geo.to_local(Polygon(ll) if closed else LineString(ll), local)
        if not g.is_valid:
            g = g.buffer(0)
        if "building" in tags and tags.get("building") != "no" and closed:
            h, src = height_from_tags(tags)
            buildings.append((g, h, src, el["id"]))
        elif tags.get("amenity") == "parking" and closed:
            parking.append(g)
        elif tags.get("natural") == "tree_row":
            line = g if g.geom_type == "LineString" else g.exterior
            n = max(1, int(line.length // tree["row_spacing_m"]))
            trees += [line.interpolate(i / n, normalized=True) for i in range(n + 1)]
        elif "highway" in tags:
            w = road_width_m(tags)
            if w and g.geom_type == "LineString":
                roads.append(g.buffer(w / 2, cap_style="flat"))
        elif closed:
            green.append(g)
    n_extra = 0
    if extra_footprints:
        osm_b = unary_union([g for g, *_ in buildings]) if buildings else Point(0, 0).buffer(0)
        for i, eg in enumerate(extra_footprints):
            g = geo.to_local(eg, local)
            if not g.is_valid:
                g = g.buffer(0)
            if g.area > 0 and g.intersects(site_l) and g.intersection(osm_b).area < 0.3 * g.area:
                buildings.append((g, None, "default", f"ms-{i + 1}"))
                n_extra += 1
    mapped = [h for _, h, _, _ in buildings if h]
    med_floors = round(statistics.median(mapped) / FLOOR_M) if len(mapped) >= 5 else None
    floors = default_floors or med_floors or setting("default_floors")
    feats, n_default = [], 0

    def add(geom_l, props):
        g = geom_l.intersection(site_l) if geom_l.geom_type != "Point" else geom_l
        if g.is_empty or (g.geom_type != "Point" and g.area < 1):
            return
        feats.append({"type": "Feature", "id": f"f{len(feats) + 1}", "geometry": mapping(geo.to_wgs84(g, local)), "properties": props})

    for g, h, src, oid in buildings:
        if default_floors or not h:
            h, src = floors * FLOOR_M, "default"
            n_default += 1
        add(g, {"feature_type": "building", "height_m": round(h, 1), "height_source": src, "osm_id": oid})
    bset = unary_union([g for g, *_ in buildings]) if buildings else Point(0, 0).buffer(0)
    road_u = unary_union(roads).difference(bset) if roads else None
    park_u = unary_union(parking).difference(bset) if parking else None
    if road_u is not None:
        add(road_u.difference(park_u) if park_u is not None else road_u, {"feature_type": "road", "name": "OSM roads (widened by class)"})
    if park_u is not None:
        add(park_u, {"feature_type": "parking", "name": "OSM car parks"})
    if green:
        add(unary_union(green).difference(bset), {"feature_type": "green_space", "name": "OSM green space"})
    for i, p in enumerate(trees):
        add(p, {"feature_type": "tree", "height_m": tree["height_m"], "canopy_radius_m": tree["canopy_radius_m"], "name": f"OSM tree {i + 1}"})
    summary = {"buildings": len(buildings), "buildings_added_from_microsoft": n_extra,"buildings_with_mapped_height": len(buildings) - n_default if not default_floors else 0,
               "default_floors": floors, "default_from": "forced (sensitivity run)" if default_floors else ("site median of mapped buildings" if med_floors else "basis default"),
               "trees": len(trees), "car_parks": len(parking), "road_segments": len(roads), "green_areas": len(green),
               "hard_surface_m2": round(sum(u.intersection(site_l).area for u in (road_u, park_u) if u is not None)),
               "site_m2": round(site_l.area)}
    return {"type": "FeatureCollection", "features": feats}, summary


# ------------------------------------------------------------------ the agreement check
def auc(inside: np.ndarray, outside: np.ndarray) -> float | None:
    """Probability that a random inside value exceeds a random outside value (ties count half): Mann–Whitney U / (n1 n2)."""
    if len(inside) == 0 or len(outside) == 0:
        return None
    from scipy.stats import rankdata

    r = rankdata(np.concatenate([inside, outside]))
    u = r[: len(inside)].sum() - len(inside) * (len(inside) + 1) / 2
    return float(u / (len(inside) * len(outside)))


def hotspot_lst_agreement(lst: np.ndarray, hot: np.ndarray, open_ground: np.ndarray, n_shifts: int = 400, min_shift_px: int = 3, seed: int = 0) -> dict:
    """Compare LST inside the hotspot mask with LST on the rest of the open ground. All arrays share one grid.

    The shift test moves the hotspot mask by random whole-pixel offsets (wrapping round the grid) at least
    `min_shift_px` away and recomputes the AUC; p is the share of shifted masks that agree at least as well.
    Keeping the mask's shape and size keeps its spatial structure, so the test is not fooled by neighbouring
    pixels being alike, as a pixel-by-pixel test would be."""
    ok = open_ground & np.isfinite(lst)
    ins, outs = lst[ok & hot], lst[ok & ~hot]
    out = {"pixels_inside": int(ins.size), "pixels_outside": int(outs.size)}
    if ins.size < 3 or outs.size < 3:
        return {**out, "auc": None, "reason": "too few open-ground pixels inside or outside the hotspots"}
    a = auc(ins, outs)
    rng = np.random.default_rng(seed)
    ny, nx = hot.shape
    shifted = []
    for _ in range(n_shifts * 50):
        dy, dx = int(rng.integers(-ny + 1, ny)), int(rng.integers(-nx + 1, nx))
        if max(abs(dy), abs(dx)) < min_shift_px:
            continue
        m = np.roll(hot, (dy, dx), axis=(0, 1))
        si, so = lst[ok & m], lst[ok & ~m]
        if si.size >= 3 and so.size >= 3:
            shifted.append(auc(si, so))
        if len(shifted) >= n_shifts:
            break
    p = (1 + sum(s >= a for s in shifted)) / (1 + len(shifted)) if shifted else None
    return {**out, "median_inside_c": round(float(np.median(ins)), 2), "median_outside_c": round(float(np.median(outs)), 2),
            "difference_c": round(float(np.median(ins) - np.median(outs)), 2), "auc": round(a, 3),
            "shift_test": {"shifts": len(shifted), "auc_shifted_median": round(float(np.median(shifted)), 3) if shifted else None, "p_value": round(p, 4) if p else None}}


def fraction_lst_agreement(lst: np.ndarray, frac: np.ndarray, open_ground: np.ndarray, n_shifts: int = 400, min_shift_px: int = 3, seed: int = 0) -> dict:
    """Spearman correlation between the share of each open-ground pixel covered by hotspots and its LST, with the same
    shift test. Unlike the inside/outside split it keeps narrow street hotspots that cover less than half a pixel."""
    from scipy.stats import spearmanr

    ok = open_ground & np.isfinite(lst)
    if ok.sum() < 10 or np.ptp(frac[ok]) == 0:
        return {"spearman": None, "reason": "too few pixels or no variation in hotspot cover"}
    rho = float(spearmanr(frac[ok], lst[ok]).statistic)
    rng = np.random.default_rng(seed)
    ny, nx = frac.shape
    shifted = []
    while len(shifted) < n_shifts:
        dy, dx = int(rng.integers(-ny + 1, ny)), int(rng.integers(-nx + 1, nx))
        if max(abs(dy), abs(dx)) < min_shift_px:
            continue
        f = np.roll(frac, (dy, dx), axis=(0, 1))
        if np.ptp(f[ok]) > 0:
            shifted.append(float(spearmanr(f[ok], lst[ok]).statistic))
    p = (1 + sum(s >= rho for s in shifted)) / (1 + len(shifted))
    return {"pixels": int(ok.sum()), "spearman": round(rho, 3), "shift_test": {"shifts": len(shifted), "spearman_shifted_median": round(float(np.median(shifted)), 3), "p_value": round(p, 4)}}


def coverage(geoms_local, transform, shape_, factor: int = 10) -> np.ndarray:
    """Share of each grid cell covered by the geometries (super-sampled rasterisation)."""
    from affine import Affine
    from rasterio.features import rasterize

    geoms = [g for g in geoms_local if not g.is_empty]
    if not geoms:
        return np.zeros(shape_, float)
    fine = transform * Affine.scale(1 / factor)
    r = rasterize([(mapping(g), 1) for g in geoms], out_shape=(shape_[0] * factor, shape_[1] * factor), transform=fine, fill=0, dtype="uint8")
    return r.reshape(shape_[0], factor, shape_[1], factor).mean(axis=(1, 3))


# ------------------------------------------------------------------ one site
def site_box(lat: float, lon: float, half_m: float):
    local = geo.utm_crs_for(lat, lon)
    c = geo.to_local(Point(lon, lat), local)
    return geo.to_wgs84(box(c.x - half_m, c.y - half_m, c.x + half_m, c.y + half_m), local), local


def run_site(key: str, s: dict, half_m: float, default_floors: float | None, keep: Path | None) -> dict:
    from urbanova.engine import analyse

    site, local = site_box(s["latitude"], s["longitude"], half_m)
    with recording.use(recording.MemoryRecorder()):
        body = fetch_osm(site)
    design, summary = build_design(body, site, local, default_floors, extra_footprints(key))
    req = {"contract_version": "1.3", "request_id": f"real-site-{key}", "site": {"latitude": s["latitude"], "longitude": s["longitude"], "boundary": mapping(site)},
           "designs": [{"id": "existing", "name": f"{s['label']}: existing buildings (open data)", "kind": "baseline", "features": design}],
           "settings": {"modules": ["climate_baseline", "land_cover", "urban_form", "vegetation", "surface_heat", "solar_shade", "heat_stress", "hotspots"],
                        "lst_downscale": True}}
    tmp = Path(tempfile.mkdtemp(prefix=f"urbanova_real_{key}_"))
    t0 = time.monotonic()
    res = analyse(req, tmp)
    secs = time.monotonic() - t0
    d = res["designs"][0]
    met = {m["metric_name"]: m["value"] for m in d["metrics"] if m["state"] == "available"}
    hs = d.get("hotspots") or []
    out = {"site": key, "label": s["label"], "latitude": s["latitude"], "longitude": s["longitude"], "size_m": 2 * half_m,
           "osm_snapshot": (body.get("osm3s") or {}).get("timestamp_osm_base"), "design": summary, "seconds": round(secs),
           "modules": {k: v["status"] for k, v in d["modules"].items() if v["status"] != "skipped"},
           "reasons": {k: v.get("reason") for k, v in d["modules"].items() if v["status"] in ("unavailable", "failed", "blocked", "partial")},
           "hotspots": {"count": len(hs), "by_type": _count(t for h in hs for t in h.get("types", [])),
                        "by_severity": _count(h.get("severity") for h in hs), "area_m2": round(sum(h.get("area_m2") or 0 for h in hs if not h.get("site_wide")))},
           "metrics": {k: met.get(k) for k in ("building_coverage_ratio_pct", "green_space_pct", "lst_site_median_c", "lst_ds_site_median_c", "lst_scenes_used")}}
    out["checks"] = {}
    for label, name in (("observed_landsat", "lst_composite_c.tif"), ("downscaled_30m", "lst_downscaled_30m_c.tif")):
        tif = next(tmp.rglob(name), None)
        out["checks"][label] = agreement_from_run(tif, hs, design, local) if tif else {"auc": None, "reason": f"{name} not produced"}
    if keep:
        keep.mkdir(parents=True, exist_ok=True)
        for name in ("lst_composite_c.tif", "lst_downscaled_30m_c.tif"):
            f = next(tmp.rglob(name), None)
            if f:
                shutil.copy(f, keep / name)
        (keep / "design_open_data.geojson").write_text(json.dumps(design, ensure_ascii=False), encoding="utf-8")
        (keep / "hotspots.geojson").write_text(json.dumps({"type": "FeatureCollection", "features": [
            {"type": "Feature", "geometry": h["geometry"], "properties": {k: h.get(k) for k in ("number", "types", "severity", "area_m2")}}
            for h in hs if h.get("geometry")]}, ensure_ascii=False), encoding="utf-8")
    shutil.rmtree(tmp, ignore_errors=True)
    return out


def _count(items) -> dict:
    c: dict = {}
    for i in items:
        c[i] = c.get(i, 0) + 1
    return c


def agreement_from_run(tif: Path, hotspots: list, design: dict, local: str) -> dict:
    import rasterio
    from pyproj import Transformer
    from shapely.ops import transform as tr

    lst, transform, crs, _ = read_raster(tif)
    to = Transformer.from_crs("EPSG:4326", crs, always_xy=True).transform
    hot_g = [tr(to, shape(h["geometry"])) for h in hotspots if h.get("geometry") and not h.get("site_wide") and set(h.get("types", [])) & {"H1", "H3"}]
    bld_g = [tr(to, shape(f["geometry"])) for f in design["features"] if f["properties"]["feature_type"] == "building"]
    site_g = tr(to, unary_union([shape(f["geometry"]) for f in design["features"]]).envelope)
    frac = coverage(hot_g, transform, lst.shape)
    in_site = coverage([site_g], transform, lst.shape) >= 0.5
    open_ground = in_site & (coverage(bld_g, transform, lst.shape) < 0.5)
    res = detrend(lst, open_ground)
    return {**hotspot_lst_agreement(lst, frac >= 0.5, open_ground), "hotspot_cover_vs_lst": fraction_lst_agreement(lst, frac, open_ground),
            "exploratory_gradient_removed": {
                "note": "Added after seeing the Garden City map: a plane fitted to the LST (site-wide gradient, e.g. the Nile) is removed first. Exploratory.",
                **{k: v for k, v in hotspot_lst_agreement(res, frac >= 0.5, open_ground).items() if k in ("auc", "difference_c", "shift_test")},
                "hotspot_cover_vs_lst": fraction_lst_agreement(res, frac, open_ground)}}


def detrend(lst: np.ndarray, ok: np.ndarray) -> np.ndarray:
    """LST minus a least-squares plane a + b·col + c·row fitted on the open-ground pixels."""
    rows, cols = np.indices(lst.shape)
    m = ok & np.isfinite(lst)
    if m.sum() < 10:
        return lst
    A = np.column_stack([np.ones(m.sum()), cols[m], rows[m]])
    coef, *_ = np.linalg.lstsq(A, lst[m], rcond=None)
    return lst - (coef[0] + coef[1] * cols + coef[2] * rows)


def load_kept(key: str) -> tuple[list, dict, str]:
    keep = site_dir(key)
    s = SITES[key]
    site, local = site_box(s["latitude"], s["longitude"], float(setting("site_half_m")))
    dpath = keep / "design_open_data.geojson"
    if dpath.exists():
        design = read_json(dpath, "saved open-data design")
    else:  # rebuilt from the cached Overpass response (same query, same snapshot)
        with recording.use(recording.MemoryRecorder()):
            design, _ = build_design(fetch_osm(site), site, local, None, extra_footprints(key))
        dpath.write_text(json.dumps(design, ensure_ascii=False), encoding="utf-8")
    hs = [{"geometry": f["geometry"], **f["properties"]} for f in read_json(keep / "hotspots.geojson", "saved hotspots")["features"]]
    return hs, design, local


def make_map(key: str, title: str) -> Path:
    """LST (observed Landsat) with the engine's hotspots outlined and buildings in grey: case_studies/real_sites/<key>/map.png."""
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    import rasterio
    from pyproj import Transformer
    from shapely.ops import transform as tr

    keep = site_dir(key)
    hs, design, _ = load_kept(key)
    lst, _, crs, b = read_raster(keep / "lst_composite_c.tif")
    to = Transformer.from_crs("EPSG:4326", crs, always_xy=True).transform
    site_g = tr(to, unary_union([shape(f["geometry"]) for f in design["features"]]).envelope)
    fig, ax = plt.subplots(figsize=(7.5, 7))
    im = ax.imshow(lst, extent=(b.left, b.right, b.bottom, b.top), cmap="inferno", interpolation="nearest")
    for f in design["features"]:
        if f["properties"]["feature_type"] == "building":
            for p in getattr(tr(to, shape(f["geometry"])), "geoms", [tr(to, shape(f["geometry"]))]):
                ax.fill(*p.exterior.xy, color="#bbbbbb", alpha=0.55, lw=0)
    for h in hs:
        g = tr(to, shape(h["geometry"]))
        for p in getattr(g, "geoms", [g]):
            if p.geom_type == "Polygon":
                ax.plot(*p.exterior.xy, color="#00e5ff", lw=0.8)
    ax.plot(*site_g.exterior.xy, color="white", lw=1.2, ls="--")
    x0, y0, x1, y1 = site_g.buffer(60).bounds
    ax.set_xlim(x0, x1)
    ax.set_ylim(y0, y1)
    ax.set_xticks([])
    ax.set_yticks([])
    ax.set_title(f"{title}\nLandsat land surface temperature (°C), engine hotspots (cyan), buildings (grey)", fontsize=9)
    fig.colorbar(im, ax=ax, fraction=0.046, pad=0.02, label="°C")
    credit = "Data: © OpenStreetMap contributors (ODbL); Landsat C2 L2, USGS (public domain)"
    if VARIANT["footprints"] == "osm_ms":
        credit += "; Microsoft Global ML Building Footprints (ODbL)"
    fig.text(0.01, 0.01, credit, fontsize=7)
    out = keep / "map.png"
    fig.savefig(out, dpi=130, bbox_inches="tight")
    plt.close(fig)
    return out


def cross_site(rows: list) -> dict | None:
    """Expected: the open New Cairo site has more hotspot area and hotter ground than dense, tree-lined Garden City."""
    by = {r["site"]: r for r in rows}
    if not {"garden_city", "new_cairo"} <= set(by):
        return None
    share = {k: round(r["hotspots"]["area_m2"] / (r["size_m"] ** 2) * 100, 1) for k, r in by.items()}
    lst = {k: r["metrics"]["lst_site_median_c"] for k, r in by.items()}
    return {"hotspot_area_share_pct": share, "lst_site_median_c": lst, "new_cairo_more_hotspot_area": share["new_cairo"] > share["garden_city"],
            "new_cairo_hotter_lst": None if None in lst.values() else lst["new_cairo"] > lst["garden_city"],
            "note": "Two sites only: consistent with expectation, not evidence on its own."}


def recheck() -> int:
    """Recompute the agreement checks and maps from the kept files, without re-running the engine."""
    path = result_path()
    data = read_json(path, "case-study results")
    for row in data["sites"]:
        key = row["site"]
        hs, design, local = load_kept(key)
        for label, name in (("observed_landsat", "lst_composite_c.tif"), ("downscaled_30m", "lst_downscaled_30m_c.tif")):
            tif = site_dir(key) / name
            if tif.exists():
                row["checks"][label] = agreement_from_run(tif, hs, design, local)
        print(key, json.dumps(row["checks"], ensure_ascii=False))
        print("map:", make_map(key, row["label"]))
    data["cross_site"] = cross_site(data["sites"])
    print("cross-site:", data["cross_site"])
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return 0


# ------------------------------------------------------------------ survey and main
def survey(half_m: float) -> None:
    for name, lat, lon in SURVEY:
        site, local = site_box(lat, lon, half_m)
        with recording.use(recording.MemoryRecorder()):
            body = fetch_osm(site)
        _, s = build_design(body, site, local)
        print(f"{name:22s} buildings {s['buildings']:4d} (mapped height {s['buildings_with_mapped_height']:3d})  trees {s['trees']:4d}  "
              f"car parks {s['car_parks']:3d}  hard {s['hard_surface_m2']:7d} m²")
        time.sleep(2)


def main() -> int:
    args = sys.argv[1:]
    if "--footprints" in args:
        VARIANT["footprints"] = args[args.index("--footprints") + 1]
    half_m = float(setting("site_half_m"))
    if "--survey" in args:
        survey(half_m)
        return 0
    if "--recheck" in args:
        return recheck()
    only = args[args.index("--site") + 1] if "--site" in args else None
    rows = []
    for key, s in SITES.items():
        if only and key != only:
            continue
        print(f"== {s['label']}", flush=True)
        main_run = run_site(key, s, half_m, None, site_dir(key))
        sens = {f"{f}_floors": run_site(key, s, half_m, f, None)["checks"]["observed_landsat"] for f in setting("sensitivity_floors")}
        main_run["height_sensitivity_observed_landsat"] = sens
        rows.append(main_run)
        print(json.dumps({k: main_run[k] for k in ("design", "hotspots", "metrics", "checks", "seconds")}, ensure_ascii=False), flush=True)
    result = {"generated_at": recording.now(), "method": __doc__.strip().splitlines()[0], "settings": basis.get("real_site.open_data")["value"],
              "sites": rows, "cross_site": cross_site(rows),
              "sources": {"OpenStreetMap": "© OpenStreetMap contributors, ODbL 1.0", "Landsat Collection 2 Level-2": "USGS, public domain (via Microsoft Planetary Computer)",
                          "Sentinel-2 L2A / ESA WorldCover": "Copernicus / ESA, free and open (via Microsoft Planetary Computer)"}}
    path = result_path()
    if only and path.exists():  # keep the other site's result
        old = read_json(path, "previous case-study results")
        result["sites"] = [r for r in old.get("sites", []) if r["site"] != only] + rows
        result["cross_site"] = cross_site(result["sites"])
    path.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    for r in rows:
        print("map:", make_map(r["site"], r["label"]))
    print("wrote", path)
    return 0


if __name__ == "__main__":
    sys.exit(main())
