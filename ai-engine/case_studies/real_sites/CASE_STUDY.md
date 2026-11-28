# Real-site case study from open data (S19, 21 Nov 2026)

**What this is:** the full URBANOVA engine run on two *existing* Egyptian neighbourhoods, built only from open data,
with the engine's hotspots compared against satellite surface temperature.
**What this is not:** a pilot. There is no client, no users, no planning conditions and no prices for these plots (D2 stays open).

Reproduce: `python scripts/case_study_real_site.py` (needs internet, about 40 min per site with the height-sensitivity runs);
`--recheck` recomputes the checks and maps from the files in this folder. Full numbers: `validation/real_site_check.json`.

## The two sites (600 m × 600 m each)

| | Garden City, Cairo | Al Rehab City centre, New Cairo |
|---|---|---|
| Character | Old, dense, mid-rise, curved tree-lined streets, Nile to the west | New town centre: wide roads, car parks, a mall, little shade |
| OSM buildings (with mapped height) | 278 (10) | 66 (1) |
| Height used where unmapped | 8 floors (median of the 10 mapped) | 4 floors (basis default) |
| Building coverage / green space | 33.1 % / 2.8 % | 4.2 % / 1.5 % |
| Engine hotspots | 215 (210 sun-exposed hard surface, 5 shade deficit) | 44 (35 / 9) |
| Hotspot area share of the site | 23.0 % | 30.1 % |
| Landsat site median LST (6 clear hot-season scenes) | 42.1 °C | 43.9 °C |

Maps: [garden_city/map.png](garden_city/map.png), [new_cairo/map.png](new_cairo/map.png). They show Landsat LST, the engine's hotspots in cyan, and buildings in grey.

## Does the engine flag hotspots where the ground is really hot?

The comparison uses open ground only (buildings removed, because hot roofs are not hotspots). It measures:
- **AUC:** the chance that a hotspot pixel is hotter than a non-hotspot pixel (0.5 = no relation);
- **Shift test:** the same hotspot pattern moved around the site 400 times, so that neighbouring pixels being alike cannot fake agreement;
- **Spearman:** a second measure using each pixel's share of hotspot cover, which keeps narrow street hotspots.

| Planned test, observed Landsat LST | Garden City | Rehab City |
|---|---|---|
| Median LST, hotspot vs other open ground | 42.15 vs 42.08 °C (+0.06) | 44.61 vs 43.57 °C (+1.04) |
| AUC (shift-test p) | 0.555 (p = 0.45) | 0.721 (p = 0.22) |
| Hotspot cover vs LST, Spearman (p) | 0.22 (p = 0.39) | 0.21 (p = 0.30) |
| Same on the 30 m downscaled LST: AUC (p) | 0.564 (p = 0.41) | 0.752 (p = 0.14) |
| Height sensitivity: AUC with all buildings at 2 / 8 floors | 0.525 / 0.537 | 0.721 / 0.719 |

**Result: no statistically significant agreement at either site.** At Rehab City the direction is the expected one:
hotspot ground is about 1 °C hotter, and about seven in ten pixel pairs order the right way. But a hotspot pattern of the same shape placed
elsewhere on the site does about as well 22 % of the time. At Garden City there is no relation. The result does not depend on the
assumed building heights.

**Cross-site** (expected, and holds): the open New Cairo site has more hotspot area (30 % vs 23 %) and hotter ground
(43.9 vs 42.1 °C) than dense, shaded Garden City. Two sites only: consistent with expectation, not evidence on its own.

**Exploratory (decided after seeing the Garden City map):** the strongest pattern at Garden City is a west-to-east gradient of
about 8 °C, cooler towards the Nile, which the engine does not model (off-site water). Removing a plane fitted to the LST did *not*
reveal agreement at Garden City (AUC 0.49). At Rehab City it gave p ≈ 0.02–0.03 on the downscaled field. That is 2 of 16
exploratory numbers, so it is not evidence.

## Re-run with complete building footprints (OSM + Microsoft)

OSM is missing most of Rehab City's residential blocks. I added Microsoft Global ML Building Footprints (release 3 Feb 2026,
ODbL) wherever OSM has no building: a footprint was added when less than 30 % of it overlaps an OSM building.
Microsoft has no heights for Egypt, so the same default floors apply.
Outputs: `garden_city_osm_ms/`, `new_cairo_osm_ms/`, and `validation/real_site_check_osm_ms.json`.

| Planned test, observed Landsat LST | Garden City | Rehab City |
|---|---|---|
| Buildings (added from Microsoft) | 335 (+57) | 217 (+151) |
| Building coverage | 40.4 % (was 33.1 %) | 26.9 % (was 4.2 %) |
| Hotspots (area share) | 301 (22.2 %) | 143 (28.4 %) |
| LST hotspot vs other open ground | −0.06 °C | +1.09 °C |
| AUC (shift-test p) | 0.549 (p = 0.48) | 0.732 (p = 0.21) |
| Same with all buildings at 2 / 8 floors | 0.515 / 0.531 | 0.732 / 0.729 |

**The planned result does not change:** there is still no significant street-level agreement. The missing buildings were not the reason.
Exploratory, on the gradient-removed 30 m downscaled field, the hotspot-cover correlation reaches p = 0.0025 at both sites
(Spearman 0.21 and 0.23). It is one of many exploratory numbers, so it is a lead for the ground check, not a finding.

## Why the agreement is weak (what the numbers can and cannot say)
1. **Scale.** Landsat thermal is measured at about 100 m (delivered on a 30 m grid). Garden City's hotspots are 8–20 m streets
   between buildings, so one thermal pixel mixes roofs, street and trees. The engine works at street scale; the satellite cannot see it.
2. **Different quantities.** Hotspots are built from hours in sun at strong felt heat (UTCI) on the hot design day. Landsat measures
   the surface temperature once, at about 10:30 in the morning, when many streets are still in building shade.
3. **Missing data.** Most of Rehab City's residential blocks are not in OpenStreetMap. Adding them from Microsoft's footprints did
   not change the result (see above). Heights are almost never mapped in Cairo (11 of 552 buildings), and the result barely
   moves between 2 and 8 floors.
4. **Off-site effects.** The Nile cools western Garden City, and the engine only models what is on the site.

**Takeaway for the defence:** the engine runs end to end on real, messy Egyptian neighbourhoods, and its site-level picture matches
the satellite (more hotspot area where the ground is hotter). Satellite thermal data is too coarse to confirm *street-level* hotspot
positions. That needs ground measurement (a handheld IR thermometer or a few loggers on a hot afternoon), or higher-resolution thermal imagery.

## Next steps that would strengthen it
- **A ground check** (the one step that can settle street-level agreement): surface temperature at 10–20 points in and out of the flagged hotspots on a hot afternoon, at either site.
- **A real pilot** (D2): a real design, real planning conditions and real users.

Sources and licences: [SOURCES.md](SOURCES.md).
