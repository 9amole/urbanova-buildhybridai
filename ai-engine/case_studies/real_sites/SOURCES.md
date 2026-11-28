# Sources and licences (real-site case study)

| Data | Used for | Licence and credit |
|---|---|---|
| OpenStreetMap (Overpass API, snapshot recorded in `validation/real_site_check.json`) | Buildings, building height or levels, roads, car parks, green space, trees | © OpenStreetMap contributors, Open Database License (ODbL) 1.0. `design_open_data.geojson` and `hotspots.geojson` are derived from OSM and are shared under the same licence. |
| Microsoft Global ML Building Footprints (release 2026-02-03, Egypt tile 122121122) | Buildings missing from OSM, in the `*_osm_ms` runs (`<site>/microsoft_buildings.geojson`) | © Microsoft, Open Data Commons Open Database License (ODbL). |
| Landsat Collection 2 Level-2 surface temperature (USGS), via Microsoft Planetary Computer | Observed land surface temperature (`lst_composite_c.tif`) | USGS, public domain. Credit: "Landsat data courtesy of the U.S. Geological Survey". |
| Sentinel-2 L2A (Copernicus) and ESA WorldCover, via Microsoft Planetary Computer | NDVI and land cover for the 30 m downscaling (`lst_downscaled_30m_c.tif`) | Copernicus Sentinel data, free and open. ESA WorldCover, CC BY 4.0. |
| Climate and weather providers (as in every engine run) | Hot design day and heat stress | As recorded in each run's provenance (`urbanova/providers/weather.py`). |

**Assumptions** (basis record `real_site.open_data`, a project choice awaiting approval):
- road widths per OSM road class when no width is mapped;
- 3.2 m per floor;
- the default floors for unmapped buildings;
- the tree canopy size.
