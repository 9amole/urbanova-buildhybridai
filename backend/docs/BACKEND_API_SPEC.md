# Urbanova Analysis Endpoint — API Contract
> **Schema version:** 2.0 &nbsp;|&nbsp; **Pipeline version:** 4.0 &nbsp;|&nbsp; **Audience:** Backend integration team

---

## Overview

The analysis engine is a Python pipeline (not yet an HTTP service). This document specifies the
exact **request** the backend accepts and the exact **response** the pipeline must return, derived
directly from the production Python schemas. The Backend persists an accepted request as a queued
job and returns `202 Accepted`; the pipeline response below is what a later execution increment
will validate and store.

---

## Endpoint

```
POST /api/v1/analysis/run
Content-Type: application/json
X-Project-Id: <project-guid>
```

The Backend accepts this request as a **durable asynchronous job**: the validated effective
request is mapped to the Python `AnalysisRequestSchema` body, canonicalized, hashed and persisted
as a `queued` `AnalysisJob`. Submission never invokes the pipeline. A successful submission
answers:

```
202 Accepted
Location: /api/v1/analysis/status/{job_id}
Content-Type: application/json

{
  "job_id": "0f7c2f5e-...",
  "status": "queued",
  "status_url": "/api/v1/analysis/status/0f7c2f5e-...",
  "result_url": "/api/v1/analysis/result/0f7c2f5e-..."
}
```

The body has exactly these four snake_case fields (no request JSON, hash, mode, credentials, row
version, completion time or result body). A new job always starts `queued`; an idempotent replay
returns the same `job_id` with its current `queued`/`running` status. Idempotency scope is
submitting user + project + canonical request hash, enforced by a filtered unique index in SQL
Server; terminal (`succeeded`/`failed`) jobs are never reused. Poll
`GET /api/v1/analysis/status/{job_id}` for lifecycle state and
`GET /api/v1/analysis/result/{job_id}` for the stored pipeline response
(`409 ANALYSIS_NOT_READY` while queued/running). No execution worker exists in this increment, so
every accepted job remains `queued`.

---

## 1 — REQUEST BODY

```jsonc
{
  // Required
  "site_geojson": { ... },          // GeoJSON FeatureCollection OR Feature — site boundary polygon
                                     // Must be a valid Polygon / MultiPolygon in WGS84 (EPSG:4326)

  // Optional — defaults shown
  "grid_resolution_m": 30,          // int | float — analysis grid cell size in metres
                                     // (default: 30; accepted range: 10–1000 inclusive)
  "analysis_year":  2026,           // int — year for satellite scene search
                                     // (default: current year; accepted range: 2013–2030 inclusive)
  "analysis_month": 10,             // int 1–12 — month (default: current month)
  "clip_to_boundary": false,        // bool — clip grid cells to site polygon edge (default: false)
  "data_confidence_override": null  // "HIGH" | "MEDIUM" | "LOW" | null
                                     // null = auto-detected from satellite fill rate
}
```

**Backend contract notes (this repository):**

- This six-member shape is the complete public contract. Project, job, output, configuration,
  credential and scientific-control fields are rejected; unknown members are never ignored.
- `grid_resolution_m` and `analysis_year` use the approved AI/Data ranges shown above. The
  Python `PipelineConfigSchema` itself accepts any positive `cell_size_m`; the Backend deliberately
  applies the tighter 10–1000 m handoff range.
- `data_confidence_override` remains reserved and null-only in this phase. Every non-null value is
  rejected with `PIPELINE_REQUEST_CONFIDENCE_OVERRIDE_FORBIDDEN`.
- Server-owned settings (execution mode, cloud cover, hotspot percentile/minimum TRI, HTTP
  retry/timeout) are **not** public request members. They are configured under `AiPipeline` and
  mapped internally; see `AI_PIPELINE_INTEGRATION.md`.
- The current Python runner hardcodes `clip_to_boundary=False` and takes
  `include_satellite_pixels` as a separate argument. The Backend accepts and validates
  `clip_to_boundary` but cannot make the current runner honor `true`; this gap is tracked in
  `AI_PIPELINE_OPEN_QUESTIONS.md`.

### `site_geojson` shape (minimum valid input)

```json
{
  "type": "Feature",
  "properties": {
    "site_id":   "SITE-EG-2024-001",
    "site_name": "New Cairo District 5",
    "governorate": "Cairo",
    "district":  "New Cairo"
  },
  "geometry": {
    "type": "Polygon",
    "coordinates": [
      [
        [31.45, 30.02],
        [31.50, 30.02],
        [31.50, 30.06],
        [31.45, 30.06],
        [31.45, 30.02]
      ]
    ]
  }
}
```

**Required `properties` fields:**

| Field | Type | Example |
|-------|------|---------|
| `site_id` | string | `"SITE-EG-2024-001"` |
| `site_name` | string | `"New Cairo District 5"` |
| `governorate` | string | `"Cairo"` |
| `district` | string | `"New Cairo"` |

---

## 2 — SUCCESS RESPONSE

```
HTTP 200 OK
Content-Type: application/json
```

The response is the **Urbanova Output Contract v2.0** — a single JSON object with exactly **9 top-level domain objects** plus one `_schema` metadata block.

```jsonc
{
  "_schema": { ... },           // object — metadata / audit trail
  "site_profile": { ... },      // object 1 — site identity
  "analysis_results": { ... },  // object 2 — satellite variable statistics
  "thermal_risk": { ... },      // object 3 — TRI scores and distribution
  "problem_areas": { ... },     // object 4 — hotspot clusters
  "cause_attribution": { ... }, // object 5 — root cause breakdown
  "recommendations": { ... },   // object 6 — intervention plan
  "expected_impact": { ... },   // object 7 — post-intervention delta estimates
  "cost_estimate": { ... },     // object 8 — capital cost breakdown (EGP, 2026)
  "future_predictions": { ... } // object 9 — SSP2/SSP5 climate scenario projections
}
```

---

### `_schema` (metadata)

```jsonc
{
  "version": "2.0",
  "generator": "Urbanova AI Pipeline v4.0",
  "generated_at": "2026-10-15T16:00:00Z",   // ISO-8601 UTC
  "data_confidence": "LOW",                  // "HIGH" | "MEDIUM" | "LOW"
  "tri_active_weights": {
    "LST":   0.30,
    "NDVI":  0.20,
    "ISF":   0.20,
    "SVF":   0.15,
    "Solar": 0.10,
    "BCR":   0.05
  }
}
```

**`data_confidence` rules:**

| Value | Meaning |
|-------|---------|
| `HIGH` | All satellite bands (LST, NDVI, ISF) ≥ 80% zone coverage |
| `MEDIUM` | At least one satellite band populated; others fall back to proxy |
| `LOW` | All satellite bands missing; TRI computed from OSM/PVGIS proxies only |

---

### Object 1 — `site_profile`

```jsonc
{
  "site_id":     "SITE-EG-2024-001",
  "site_name":   "New Cairo District 5",
  "governorate": "Cairo",
  "district":    "New Cairo",
  "country":     "Egypt",
  "location": {
    "centroid_lat": 30.04,
    "centroid_lon": 31.47,
    "utm_zone":  "36N",
    "utm_epsg":  32636,
    "bounding_box": {
      "min_lon": 31.45, "min_lat": 30.02,
      "max_lon": 31.50, "max_lat": 30.06
    }
  },
  "site_metrics": {
    "area_m2":           1250000.0,
    "area_ha":           125.0,
    "perimeter_m":       4800.0,
    "total_zones":       411,
    "grid_resolution_m": 30.0
  },
  "data_sources_used": ["LANDSAT_HLS", "OSM", "PVGIS_SARAH2", "SENTINEL2_L2A"],
  "analysis_date": "2026-10-15T16:00:00Z"
}
```

---

### Object 2 — `analysis_results`

Site-level **summary statistics** for each measured variable. No per-zone rows here.

```jsonc
{
  "variables": {
    "LST_C": {
      "stats": { "count": 380, "min": 28.1, "max": 52.4, "mean": 39.7, "median": 39.1 },
      "availability": { "available": 380, "total": 411, "coverage_pct": 92.5 },
      "source": "Landsat 8/9 HLS",
      "unit": "degC"
    },
    "NDVI": {
      "stats": { "count": 390, "min": -0.05, "max": 0.45, "mean": 0.08, "median": 0.07 },
      "availability": { "available": 390, "total": 411, "coverage_pct": 94.9 },
      "source": "Sentinel-2 L2A",
      "unit": "index [-1,1]"
    },
    "Albedo":          { ... },   // fraction [0,1] — Sentinel-2 L2A
    "ISF":             { ... },   // fraction [0,1] — Impervious Surface Fraction
    "Elevation_m":     { ... },   // metres — Copernicus DEM GLO-30
    "GHI_mean_Wm2":    { ... },   // W/m² — PVGIS TMY
    "BCR_osm":         { ... },   // fraction [0,1] — Building Coverage Ratio (OSM)
    "sky_view_factor": { ... },   // fraction [0,1] — OSM height estimate
    "green_fraction":  { ... }    // fraction [0,1] — OSM landuse
  },
  "data_confidence": "LOW",
  "note": "Variables with 0% satellite coverage fall back to OSM/PVGIS proxy values..."
}
```

---

### Object 3 — `thermal_risk`

```jsonc
{
  "formula": {
    "description": "TRI = w1*LST_norm + w2*(1-NDVI_norm) + w3*ISF_norm + w4*SVF_norm + w5*Solar_norm + w6*BCR_norm",
    "weights": { "LST": 0.30, "NDVI": 0.20, "ISF": 0.20, "SVF": 0.15, "Solar": 0.10, "BCR": 0.05 },
    "normalization": "Site-wide min-max with 2nd/98th percentile clipping."
  },
  "site_statistics": {
    "min": 0.12, "max": 0.91,
    "mean": 0.54, "median": 0.55,
    "p75": 0.67, "p90": 0.78
  },
  "classification": {
    "thresholds": {
      "acceptable": { "min": 0.00, "max": 0.35, "label": "No significant intervention needed" },
      "moderate":   { "min": 0.35, "max": 0.60, "label": "Monitor; low-cost interventions recommended" },
      "problem":    { "min": 0.60, "max": 1.00, "label": "Priority intervention area" }
    },
    "counts":      { "acceptable": 55, "moderate": 180, "problem": 176 },
    "percentages": { "acceptable": 13.4, "moderate": 43.8, "problem": 42.8 }
  },
  "distribution": [
    { "range": "0.0-0.1", "zone_count": 0,  "pct": 0.0  },
    { "range": "0.1-0.2", "zone_count": 12, "pct": 2.9  },
    // ... 10 bins total, covering [0.0, 1.0]
  ],
  "zone_scores": [
    // Array of ALL zones, sorted by tri_score DESC
    {
      "zone_id":         "Z-247",
      "tri_score":       0.91,
      "condition_class": "problem",      // "acceptable" | "moderate" | "problem"
      "tri_percentile":  99.5,
      "dominant_cause":  "LST"
    },
    // ...
  ]
}
```

---

### Object 4 — `problem_areas`

```jsonc
{
  "summary": {
    "total_hotspot_zones":   48,
    "total_problem_zones":  176,
    "total_moderate_zones": 180,
    "hotspot_cluster_count": 5,
    "hotspot_total_area_m2": 43200.0,
    "hotspot_pct_of_site":   11.7
  },
  "hotspot_clusters": [
    {
      "cluster_id":   1,
      "cluster_rank": 1,       // 1 = most severe
      "zone_count":   12,
      "zone_ids":     ["Z-247", "Z-248", "Z-249", ...],
      "tri_stats":    { "mean": 0.87, "max": 0.91, "min": 0.83 },
      "primary_cause": "LST",
      "bounding_box": { "min_lat": 30.03, "max_lat": 30.04, "min_lon": 31.46, "max_lon": 31.47 },
      "centroid":     { "lat": 30.035, "lon": 31.465 },
      "total_area_m2": 10800.0
    }
    // up to N clusters
  ],
  "top_individual_zones": [
    // Top 20 problem/moderate zones with detail
    {
      "zone_id":         "Z-247",
      "tri_score":       0.91,
      "condition_class": "problem",
      "is_hotspot":      true,
      "cluster_id":      1,
      "cluster_rank":    1,
      "centroid":        { "lat": 30.035, "lon": 31.465 },
      "dominant_cause":  "LST",
      "dominant_cause_label": "Land Surface Temperature",
      "intervention_priority": "immediate"  // "immediate" | "planned" | "preventive" | "none"
    }
  ]
}
```

---

### Object 5 — `cause_attribution`

```jsonc
{
  "site_dominant_cause": "LST",
  "cause_distribution": [
    { "factor": "LST",   "label": "Land Surface Temperature",    "zones": 210, "pct": 51.1 },
    { "factor": "ISF",   "label": "Impervious Surface Fraction", "zones": 98,  "pct": 23.8 },
    { "factor": "NDVI",  "label": "Vegetation Absence",          "zones": 60,  "pct": 14.6 },
    { "factor": "SVF",   "label": "Sky Exposure (Shade Deficit)","zones": 25,  "pct":  6.1 },
    { "factor": "Solar", "label": "Solar Irradiance",            "zones": 12,  "pct":  2.9 },
    { "factor": "BCR",   "label": "Building Coverage",           "zones":  6,  "pct":  1.5 }
  ],
  "site_mean_attribution_pct": {
    "LST": 42.1, "NDVI": 15.3, "ISF": 20.4, "SVF": 12.8, "Solar": 6.2, "BCR": 3.2
    // Always sums to ~100
  },
  "factor_details": [
    {
      "factor": "LST",
      "label":  "Land Surface Temperature",
      "zones_count": 210,
      "zones_pct":   51.1,
      "mean_attribution_pct": 42.1,
      "top_zones": [
        {
          "zone_id":          "Z-247",
          "tri_score":        0.91,
          "attribution_pct":  68.4,
          "cause_explanation": "This zone has a land surface temperature of 51.2°C — significantly above..."
        }
      ]
    }
  ]
}
```

---

### Object 6 — `recommendations`

```jsonc
{
  "priority_breakdown": {
    "immediate":  18,    // TRI ≥ 0.70 or cluster rank 1–2
    "planned":    95,    // TRI 0.55–0.70 or cluster rank 3–5
    "preventive": 180,   // TRI 0.35–0.55 (moderate class)
    "none":       118    // TRI < 0.35 (acceptable)
  },
  "intervention_tally": {
    "INT-01": 220,   // e.g. Cool Pavements
    "INT-02": 185,   // e.g. Urban Tree Canopy
    "INT-03": 140    // ... etc.
  },
  "zones_with_interventions": 293,
  "zone_recommendations": [
    // Sorted: immediate first, then by TRI descending
    {
      "zone_id":               "Z-247",
      "intervention_priority": "immediate",
      "condition_class":       "problem",
      "tri_score":             0.91,
      "dominant_cause":        "LST",
      "interventions": [
        {
          "rank":          1,
          "id":            "INT-01",
          "name_en":       "Cool Pavements",
          "name_ar":       "الأرصفة الباردة",
          "targets":       ["LST", "Albedo"],
          "cost_egp_zone": 45000.0
        }
      ]
    }
  ]
}
```

---

### Object 7 — `expected_impact`

```jsonc
{
  "scope":           "Priority zones (immediate + planned) only",
  "zones_assessed":  113,
  "aggregate": {
    "mean_delta_lst_c":   -2.8,    // negative = cooling
    "mean_delta_tri_abs": -0.072,  // negative = risk reduction
    "mean_delta_utci_c":  -1.9,
    "total_delta_tri_all_priority_zones": -8.12
  },
  "pre_intervention":  { "mean_tri": 0.73, "max_tri": 0.91, "median_tri": 0.72 },
  "post_intervention_estimate": { "mean_tri": 0.66, "max_tri": 0.84, "median_tri": 0.65 },
  "per_zone": [
    {
      "zone_id":     "Z-247",
      "tri_before":  0.91,
      "tri_after":   0.82,
      "delta_lst_c": -3.5,
      "delta_utci_c": -2.2
    }
  ],
  "disclaimer": "All impact estimates are literature-derived. 80% stacking discount applied..."
}
```

---

### Object 8 — `cost_estimate`

```jsonc
{
  "currency":       "EGP",
  "price_year":     2026,
  "total_cost_egp": 14750000.0,
  "by_priority": {
    "immediate_egp":  4200000.0,
    "planned_egp":    8100000.0,
    "preventive_egp": 2450000.0
  },
  "by_intervention": [
    {
      "id":            "INT-01",
      "name_en":       "Cool Pavements",
      "name_ar":       "الأرصفة الباردة",
      "zones":         220,
      "total_egp":     9900000.0,
      "cost_egp_m2":   50.0,
      "total_area_m2": 198000.0,
      "pct_of_budget": 67.1
    }
  ],
  "roi_metrics": {
    "tri_points_reduced":      8.12,
    "cost_per_tri_point_egp":  1816895.0,
    "cost_per_zone_treated_egp": 50342.0
  },
  "disclaimer": "Costs are 2026 Egypt market rate estimates..."
}
```

---

### Object 9 — `future_predictions`

```jsonc
{
  "methodology": "Rule-based scenario estimates using IPCC AR6 Chapter 10 MENA projections...",
  "baseline": {
    "period":               "1995–2014",
    "current_mean_tri":     0.54,
    "current_hotspot_zones": 48
  },
  "climate_scenarios": [
    {
      "scenario":                "SSP2-4.5",
      "scenario_label":          "Moderate emissions (SSP2-4.5)",
      "horizon_year":            2050,
      "background_warming_c":    1.5,
      "uhi_amplification_c":     0.45,
      "total_local_warming_c":   1.95,
      "projected_mean_tri":      0.618,
      "tri_increase_vs_baseline": 0.078,
      "projected_hotspot_zones_estimate": 67
    },
    // SSP2-4.5 2070, SSP5-8.5 2050, SSP5-8.5 2070 — 4 rows total
  ],
  "seasonal_context": {
    "summer_peak": {
      "months": "June–September",
      "typical_lst_offset_c":  8.0,
      "typical_utci_offset_c": 5.0,
      "note": "New Cairo peak LST can reach 48–52°C on paved surfaces in July–August."
    },
    "winter_min": {
      "months": "December–February",
      "typical_lst_offset_c":  -12.0,
      "typical_utci_offset_c": -8.0,
      "note": "UHI effect diminishes. Interventions designed for summer have minimal winter impact."
    }
  },
  "intervention_effectiveness_note": "Under SSP5-8.5, interventions designed today will offset only 50–70%..."
}
```

---

## 3 — ERROR RESPONSES

```
HTTP 422 Unprocessable Entity
```
```json
{
  "error": "VALIDATION_FAILED",
  "message": "site_profile.site_id is required.",
  "details": null
}
```

```
HTTP 500 Internal Server Error
```
```json
{
  "error": "CONTRACT_ASSEMBLY_FAILED",
  "message": "Failed to write output contract: [Errno 28] No space left on device",
  "details": { "section": "_io", "path": "/data/output/contract.json" }
}
```

**Error codes returned by the pipeline:**

| `error` code | Condition |
|---|---|
| `VALIDATION_FAILED` | Missing required fields, TRI out of range, attribution sum ≠ 100 |
| `CONTRACT_ASSEMBLY_FAILED` | IO error writing output |
| `INGESTION_FAILED` | Satellite data fetch failed |
| `PIPELINE_STEP_FAILED` | Any pipeline step terminated abnormally |
| `INSUFFICIENT_CREDENTIALS` | Earthdata/Copernicus token missing for pixel download |

---

## 4 — KEY FIELD TYPES (quick reference)

| Field | Type | Range / Notes |
|---|---|---|
| `tri_score` | float | `[0.0, 1.0]` — higher = more at risk |
| `condition_class` | string enum | `"acceptable"` / `"moderate"` / `"problem"` |
| `intervention_priority` | string enum | `"immediate"` / `"planned"` / `"preventive"` / `"none"` |
| `data_confidence` | string enum | `"HIGH"` / `"MEDIUM"` / `"LOW"` |
| `attribution_pct` | dict of float | 6 factors, always sums to ~100.0 |
| `dominant_cause` | string | `"LST"` / `"NDVI"` / `"ISF"` / `"SVF"` / `"Solar"` / `"BCR"` |
| All costs | float | EGP, year 2026, always ≥ 0 |
| All delta_lst / delta_utci | float | Negative = cooling (desired) |
| All delta_tri | float | Negative = risk reduction (desired) |
| Coordinates | float | WGS84 (EPSG:4326) lat/lon throughout |

---

## 5 — INTEGRATION NOTES

> [!IMPORTANT]
> **The pipeline is synchronous and may take 30–120 seconds** for a full satellite pull.
> The Backend exposes it as an **async job**: `POST /api/v1/analysis/run` returns `202 Accepted`
> with `job_id` and status/result URLs (and persists a `queued` job), `GET /api/v1/analysis/status/{job_id}`
> reports lifecycle state, and `GET /api/v1/analysis/result/{job_id}` serves the stored response.
> Execution, polling of the Python runner and result production are owned by a later increment;
> this repository currently stops at durable submission.

> [!NOTE]
> **All 9 objects are always present** in a successful response — even if satellite data is missing, the objects are populated with proxy-based values and `data_confidence = "LOW"`.

> [!NOTE]
> **Per-zone raw data** (all 411 zones enriched with every field) lives in the intermediate file `enriched_zones_step2.json`. The contract response contains per-zone data only inside `thermal_risk.zone_scores`, `recommendations.zone_recommendations`, and `expected_impact.per_zone`. If the frontend needs the full per-zone table, expose a separate `GET /analysis/zones/{job_id}` endpoint.
