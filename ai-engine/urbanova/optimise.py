"""Placement optimiser for generated trees and shade structures (stage S12, PHASE2_SPEC §6).

The catalogue generators place trees on an even grid and shade as the hotspot shrunk in place. This module places the
same quantity where it shades the most of the hotspot's problem:

* the target is the hotspot's own benefit unit, hour by hour: H1, hard surface in sun at each very-strong heat-stress
  hour; H3, the shade-deficit area at the afternoon hour, where a shade source also removes the deficit within D;
* a tree's cover at an hour is its canopy disc moved by the shadow offset of that hour (the same flat-canopy rule as
  analysis/solar.py), plus the disc buffered by D for H3;
* trees: greedy maximum coverage with lazy re-evaluation (the gain of a tree only shrinks as others are placed, so the
  greedy result is at least 1 - 1/e of the best placement of that many trees), keeping a minimum spacing;
* shade: rectangles of the same area in three orientations slid over the hotspot, the best one kept.

Placements are scored on a raster of `raster_m` cells (a cell counts when its centre is covered): fast, and only used to
choose places. The option's effect is measured afterwards with exact geometry by the same partial re-run as every
other option (interventions.partial_run / benefit), so an optimised option is never credited with the proxy's numbers.
Candidates and ties are taken in a fixed order, so the same design always gives the same placement.
"""

from __future__ import annotations

import heapq
import math

import numpy as np
import shapely
from scipy.ndimage import binary_dilation
from shapely.affinity import rotate
from shapely.geometry import Point, box
from shapely.ops import unary_union

from . import basis
from .analysis.hotspots import _axis_deg, cfg as hotspot_cfg, shade_deficit
from .analysis.solar import _shift, sunlit

EMPTY = Point(0, 0).buffer(0)


def setting(key: str):
    return basis.get("interventions.optimise")["value"][key]


def targets(unit: str, hs, surf: dict, sol: dict, hsd: dict) -> list[dict]:
    """What the placement should shade: [{"hour", "geom", "near_m"}]. near_m > 0 means a shade source also clears the
    target within that distance (H3 deficit rule)."""
    shade = sol.get("shade_by_hour") or {}
    out = []
    if unit == "H1":
        hard = surf["hard"].intersection(hs)
        for h in sorted(hsd.get("very_strong_hours") or []):
            if h not in shade or shade[h] is None:
                continue  # sun below the horizon (or no shadow for that hour): nothing to shade
            g = sunlit(hard, shade[h])
            if g.area > 0:
                out.append({"hour": h, "geom": g, "near_m": 0.0})
    elif unit == "H3":
        h = hotspot_cfg("cause_thresholds")["afternoon_hour"]
        g = shade_deficit(surf, sol, within=hs)
        if g.area > 0 and shade.get(h) is not None:
            out.append({"hour": h, "geom": g, "near_m": float(hotspot_cfg("deficit_distance_m"))})
    return out


def _offsets(tg: list[dict], positions: dict, height: float) -> list[tuple[float, float]]:
    return [_shift(*positions[t["hour"]], height) for t in tg]


class Proxy:
    """The targets on a raster: one boolean grid per target hour, True where the target is still uncovered."""

    def __init__(self, tg: list[dict], positions: dict, height: float, cell: float | None = None):
        self.tg, self.cell = tg, float(cell or setting("raster_m"))
        self.offs = _offsets(tg, positions, height)
        minx, miny, maxx, maxy = unary_union([t["geom"] for t in tg]).bounds
        self.x0, self.y0 = minx, miny
        nx, ny = max(1, math.ceil((maxx - minx) / self.cell)), max(1, math.ceil((maxy - miny) / self.cell))
        cx = minx + (np.arange(nx) + 0.5) * self.cell
        cy = miny + (np.arange(ny) + 0.5) * self.cell
        X, Y = np.meshgrid(cx, cy)
        # [ny, nx] each, C-contiguous so that reshape(-1) is a view (cover_disc writes through it)
        self.uncovered = [np.ascontiguousarray(shapely.contains_xy(t["geom"], X, Y)) for t in tg]
        self.shape = (ny, nx)
        self._flat: dict[tuple, np.ndarray] = {}  # (x, y, r, t) -> de-duplicated flat cell indices (disc_flat)

    def disc_cells(self, x: float, y: float, r: float, t: int) -> tuple[np.ndarray, np.ndarray]:
        """Row/column indices of the cells whose centres lie within r of (x, y) shifted by target t's shadow offset,
        together with (for near_m > 0) the cells within r + near_m of (x, y) itself."""
        out = []
        dx, dy = self.offs[t]
        ny, nx = self.shape
        for (px, py), rad in [((x + dx, y + dy), r)] + ([((x, y), r + self.tg[t]["near_m"])] if self.tg[t]["near_m"] > 0 else []):
            fi, fj = (py - self.y0) / self.cell - 0.5, (px - self.x0) / self.cell - 0.5
            ci, cj = int(round(fi)), int(round(fj))
            k = math.ceil(rad / self.cell) + 1
            ri, rj = np.arange(ci - k, ci + k + 1), np.arange(cj - k, cj + k + 1)
            # The same per-cell arithmetic as a full meshgrid, by broadcasting a row and a column (S20 run time).
            d2 = (((ri - fi) * self.cell) ** 2)[:, None] + (((rj - fj) * self.cell) ** 2)[None, :]
            keep = (d2 <= rad * rad) & ((ri >= 0) & (ri < ny))[:, None] & ((rj >= 0) & (rj < nx))[None, :]
            a, b = np.nonzero(keep)
            out.append((ri[a], rj[b]))
        if len(out) == 1:
            return out[0]
        return np.concatenate([o[0] for o in out]), np.concatenate([o[1] for o in out])

    def disc_flat(self, x: float, y: float, r: float, t: int) -> np.ndarray:
        """disc_cells as de-duplicated flat indices (the two stencils of the H3 rule overlap), memoised: the greedy search
        re-evaluates the same candidate many times."""
        key = (x, y, r, t)
        got = self._flat.get(key)
        if got is None:
            ii, jj = self.disc_cells(x, y, r, t)
            got = self._flat[key] = np.unique(ii * self.shape[1] + jj)
        return got

    def disc_gain(self, x: float, y: float, r: float) -> float:
        n = 0
        for t, unc in enumerate(self.uncovered):
            n += int(unc.reshape(-1)[self.disc_flat(x, y, r, t)].sum())
        return n * self.cell ** 2

    def cover_disc(self, x: float, y: float, r: float) -> None:
        for t, unc in enumerate(self.uncovered):
            unc.reshape(-1)[self.disc_flat(x, y, r, t)] = False

    def coverage(self, points: list[Point], r: float) -> float:
        """Proxy gain of a set of trees (their union), without changing this proxy."""
        saved = [u.copy() for u in self.uncovered]
        total = 0.0
        for p in points:
            total += self.disc_gain(p.x, p.y, r)
            self.cover_disc(p.x, p.y, r)
        self.uncovered = saved
        return total

    def mask_score(self, mask_xy: tuple[np.ndarray, np.ndarray]) -> float:
        """Cells covered by a shade footprint given as cell-centre coordinates (x, y) inside it, moved per hour."""
        xs, ys = mask_xy
        n = 0
        for t, unc in enumerate(self.uncovered):
            dx, dy = self.offs[t]
            j = np.floor((xs + dx - self.x0) / self.cell).astype(int)
            i = np.floor((ys + dy - self.y0) / self.cell).astype(int)
            ok = (i >= 0) & (j >= 0) & (i < self.shape[0]) & (j < self.shape[1])
            sel = np.zeros(self.shape, bool)
            sel[i[ok], j[ok]] = True
            if self.tg[t]["near_m"] > 0:  # H3: the footprint also clears the deficit within near_m of itself
                j0 = np.floor((xs - self.x0) / self.cell).astype(int)
                i0 = np.floor((ys - self.y0) / self.cell).astype(int)
                ok0 = (i0 >= 0) & (j0 >= 0) & (i0 < self.shape[0]) & (j0 < self.shape[1])
                foot = np.zeros(self.shape, bool)
                foot[i0[ok0], j0[ok0]] = True
                k = math.ceil(self.tg[t]["near_m"] / self.cell)
                di, dj = np.meshgrid(np.arange(-k, k + 1), np.arange(-k, k + 1), indexing="ij")
                disk = (di * di + dj * dj) * self.cell ** 2 <= self.tg[t]["near_m"] ** 2
                sel |= binary_dilation(foot, structure=disk) if foot.any() else foot
            n += int((unc & sel).sum())
        return n * self.cell ** 2


# ---------------------------------------------------------------- trees
def tree_candidates(hs, site, blocked, reach: float) -> list[Point]:
    """Grid points (fixed order) on the hotspot and on the site ground within `reach` of it, outside `blocked`."""
    return tree_search(hs, site, blocked, reach)[0]


def tree_search(hs, site, blocked, reach: float) -> tuple[list[Point], dict | None]:
    """tree_candidates plus how the grid was searched (contract 2.0 `search`): the step asked for, the step used (raised on
    large regions to stay within max_candidates) and whether the search was capped. (None) when there is no region."""
    region = hs.buffer(reach).intersection(site) if site is not None else hs.buffer(reach)
    if not blocked.is_empty:
        region = region.difference(blocked)
    if region.is_empty or region.area <= 0:
        return [], None
    requested, cap = float(setting("grid_step_m")), int(setting("max_candidates"))
    step = max(requested, math.sqrt(region.area / float(cap)))
    minx, miny, maxx, maxy = region.bounds
    xs, ys = np.meshgrid(np.arange(minx + step / 2, maxx, step), np.arange(miny + step / 2, maxy, step))
    xs, ys = xs.ravel(), ys.ravel()
    inside = shapely.contains_xy(region, xs, ys)
    cands = [Point(x, y) for x, y in zip(xs[inside], ys[inside])]
    search = {"method": "grid_greedy", "grid_step_requested_m": round(requested, 2), "grid_step_used_m": round(step, 2),
              "candidates_evaluated": len(cands), "max_candidates": cap, "mode": "capped" if step > requested + 1e-9 else "exhaustive"}
    return cands, search


def place_trees(n: int, cands: list[Point], tg: list[dict], positions: dict, radius: float, height: float, min_spacing: float,
                proxy: Proxy | None = None) -> tuple[list[Point], float]:
    """Greedy maximum coverage of the targets with `n` trees. Returns (points in pick order, proxy gain in m²(·h))."""
    if n <= 0 or not cands or not tg:
        return [], 0.0
    px = proxy or Proxy(tg, positions, height)
    xy = [(p.x, p.y) for p in cands]
    heap = [(-g, i) for i, (x, y) in enumerate(xy) if (g := px.disc_gain(x, y, radius)) > 0]
    heapq.heapify(heap)
    chosen: list[Point] = []
    total = 0.0
    # Minimum spacing against the trees already chosen, looked up in a grid of cells one spacing wide: only the 3 × 3
    # neighbouring cells can hold a tree closer than the spacing. Same test and threshold as Point.distance (S20 run time).
    limit, cell = min_spacing - 1e-9, max(float(min_spacing), 1e-6)
    near: dict[tuple[int, int], list[tuple[float, float]]] = {}

    def too_close(x: float, y: float) -> bool:
        cx, cy = math.floor(x / cell), math.floor(y / cell)
        return any(math.sqrt((x - qx) * (x - qx) + (y - qy) * (y - qy)) < limit
                   for gx in (cx - 1, cx, cx + 1) for gy in (cy - 1, cy, cy + 1) for qx, qy in near.get((gx, gy), ()))

    while heap and len(chosen) < n:
        _, i = heapq.heappop(heap)
        x, y = xy[i]
        if too_close(x, y):
            continue
        g = px.disc_gain(x, y, radius)
        if heap and g < -heap[0][0] - 1e-9:
            heapq.heappush(heap, (-g, i))  # stale: re-queue with its current gain
            continue
        if g <= 0:
            break
        chosen.append(cands[i])
        near.setdefault((math.floor(x / cell), math.floor(y / cell)), []).append((x, y))
        total += g
        px.cover_disc(x, y, radius)
    return chosen, total


def coverage(points: list[Point], tg: list[dict], positions: dict, radius: float, height: float) -> float:
    """Proxy gain of a given set of trees, on the same raster as place_trees, to compare placements fairly."""
    if not points or not tg:
        return 0.0
    return Proxy(tg, positions, height).coverage(points, radius)


# ---------------------------------------------------------------- shade structures
def _rect(cx: float, cy: float, w: float, h: float, angle_deg: float):
    return rotate(box(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2), -angle_deg, origin=(cx, cy))


def _cover(shape, t: dict, off: tuple[float, float]):
    moved = shapely.transform(shape, lambda c: c + np.array(off))
    return moved.union(shape.buffer(t["near_m"])) if t["near_m"] > 0 else moved


def _score(shape, tg: list[dict], offs: list) -> float:
    """Exact cover of a shade footprint on the targets (used for the final comparison with the grid shape)."""
    return sum(t["geom"].intersection(_cover(shape, t, off)).area for t, off in zip(tg, offs))


def place_shade(hs, area: float, tg: list[dict], positions: dict, height: float, fallback=None) -> tuple[object | None, float]:
    """The shade footprint of about `area` m² inside the hotspot that covers the most of the targets (see shade_search)."""
    g, s, _ = shade_search(hs, area, tg, positions, height, fallback)
    return g, s


def shade_search(hs, area: float, tg: list[dict], positions: dict, height: float, fallback=None) -> tuple[object | None, float, dict | None]:
    """place_shade plus how it searched (contract 2.0 `search`): centres tried, rotations, and whether the centre grid
    was coarsened (capped) on a large hotspot.

    The shade footprint of about `area` m² inside the hotspot that covers the most of the targets.

    Candidates: rectangles (aspect 1:1 and 2:1, along north, east and the hotspot's long axis) centred on a grid over the
    hotspot, clipped to it and kept when the clipped area is within 5 % of `area` (grown up to 2× to fit irregular
    shapes). They are screened on the raster; the best few are re-scored with exact geometry, together with `fallback`
    (the grid generator's shape), so the result is never worse than the grid shape."""
    if not tg or area <= 0 or hs.is_empty:
        return None, 0.0, None
    offs = _offsets(tg, positions, height)
    px = Proxy(tg, positions, height)
    cell = float(setting("raster_m"))
    minx, miny, maxx, maxy = hs.bounds
    gx, gy = np.meshgrid(np.arange(minx + cell / 2, maxx, cell), np.arange(miny + cell / 2, maxy, cell))
    gx, gy = gx.ravel(), gy.ravel()
    in_hs = shapely.contains_xy(hs, gx, gy)
    gx, gy = gx[in_hs], gy[in_hs]
    axis, _ = _axis_deg(hs)
    angles = sorted({0.0, 90.0, round(axis, 1)})
    requested = float(setting("grid_step_m"))
    step = max(requested, math.sqrt(hs.area / 60.0))  # about 60 centres: rectangles overlap a lot, more adds little
    centres = [(x, y) for y in np.arange(miny + step / 2, maxy, step) for x in np.arange(minx + step / 2, maxx, step) if hs.contains(Point(x, y))]
    search = {"method": "centres_rotations", "grid_step_requested_m": round(requested, 2), "grid_step_used_m": round(step, 2),
              "centres_evaluated": len(centres), "rotations": [float(a) for a in angles], "mode": "capped" if step > requested + 1e-9 else "exhaustive"}
    scored = []
    for aspect in (1.0, 2.0):
        w0, h0 = math.sqrt(area * aspect), math.sqrt(area / aspect)
        for ang in angles:
            a = math.radians(ang)
            ca, sa = math.cos(a), math.sin(a)
            for cx, cy in centres:
                # Cell centres of the hotspot in the rectangle's own frame (rotation by `ang` clockwise from north/east).
                u = (gx - cx) * ca - (gy - cy) * sa
                v = (gx - cx) * sa + (gy - cy) * ca
                for grow in (1.0, 1.15, 1.3, 1.5, 1.75, 2.0):
                    inside = (np.abs(u) <= w0 * grow / 2) & (np.abs(v) <= h0 * grow / 2)
                    got = inside.sum() * cell * cell
                    if got >= 0.95 * area:
                        if got <= 1.05 * area:
                            scored.append((-px.mask_score((gx[inside], gy[inside])), len(scored), cx, cy, w0 * grow, h0 * grow, ang))
                        break
    best, best_s = None, -1.0
    if fallback is not None and not fallback.is_empty:
        best, best_s = fallback, _score(fallback, tg, offs)
    scored.sort()
    for _, _, cx, cy, w, h, ang in scored[:5]:
        g = _rect(cx, cy, w, h, ang).intersection(hs)
        if g.is_empty or not (0.9 * area <= g.area <= 1.1 * area):
            continue
        s = _score(g, tg, offs)
        if s > best_s + 1e-9:
            best, best_s = g, s
    return best, max(best_s, 0.0), search


def blocked_for_trees(buildings, water, clearance: float):
    parts = []
    if buildings is not None and not buildings.is_empty:
        parts.append(buildings.buffer(clearance))
    if water is not None and not water.is_empty:
        parts.append(water)
    return unary_union(parts) if parts else EMPTY
