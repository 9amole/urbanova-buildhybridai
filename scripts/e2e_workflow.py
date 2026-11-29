"""End-to-end check of the FULL project workflow, the way the web app runs it: React -> .NET API -> bridge ->
the engine's workflow API (df668dd). Case study NC-01.

Steps (the workspace's own order): sign up, create the project in the backend, connect it to the engine (sync),
confirm the location, upload the plan, the permit PDF and the XTS test rates, verify the rules, create the baseline
and the alternative (remove the car park, lower block N2-3, add the garden/trees/canopies), readiness check, run both
designs, results (metrics, findings, hotspots, recommendations), comparison, report PDF, ask, project dashboard.
One line per check; never prints keys, tokens or passwords.

    python scripts/e2e_workflow.py [--api http://localhost:5202]
"""
from __future__ import annotations

import argparse
import json
import re
import secrets
import sys
import time
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[1]
NC01 = ROOT / "ai-engine" / "case_studies" / "new_cairo_nc01"
MAIL = ROOT / "backend" / "src" / "Urbanova.Api" / "AppData" / "mail"
sys.stdout.reconfigure(encoding="utf-8")
results: list[bool] = []


def check(ok, what: str, detail: str = "") -> bool:
    results.append(bool(ok))
    print(f"{'PASS' if ok else 'FAIL'}  {what}{f'  ({detail})' if detail else ''}", flush=True)
    return bool(ok)


def body(r: httpx.Response) -> str:
    return f"{r.status_code} {r.text[:240]}"


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", default="http://localhost:5202")
    ap.add_argument("--keep-account", action="store_true", help="write the local test account to .local/e2e-account.json (git-ignored)")
    a = ap.parse_args()
    c = httpx.Client(base_url=a.api, timeout=120)

    email, pw, since = f"wf-{secrets.token_hex(4)}@example.com", "Wf!" + secrets.token_urlsafe(12), time.time()
    r = c.post("/api/auth/register-with-company", json={"fullName": "Workflow Check", "email": email, "password": pw, "confirmPassword": pw,
               "phoneNumber": "+201000000000", "role": "Project Manager", "company": {"name": f"WF {secrets.token_hex(3)}", "companyType": "Urban Planning Firm",
               "companySize": "1-10", "industry": "Urban Planning", "country": "Egypt", "city": "Cairo", "address": "New Cairo", "website": "https://example.com"}})
    if not check(r.status_code < 300, "sign up", "" if r.status_code < 300 else body(r)):
        return 1
    code = None
    for _ in range(40):
        for f in sorted(MAIL.glob("*"), key=lambda p: p.stat().st_mtime, reverse=True) if MAIL.exists() else []:
            t = f.read_text(encoding="utf-8", errors="replace")
            if f.stat().st_mtime >= since - 1 and email in t:
                code = (re.search(r"\b(\d{6})\b", t) or [None, None])[1]
                break
        if code:
            break
        time.sleep(0.5)
    c.post("/api/auth/verify-email/otp", json={"email": email, "code": code})
    r = c.post("/api/auth/login", json={"email": email, "password": pw})
    if not check(r.status_code == 200, "login"):
        return 1
    c.headers["Authorization"] = "Bearer " + r.json()["accessToken"]
    if a.keep_account:
        (ROOT / ".local").mkdir(exist_ok=True)
        (ROOT / ".local" / "e2e-account.json").write_text(json.dumps({"email": email, "password": pw}), encoding="utf-8")
    W = "/api/workflow"

    def ok(resp: httpx.Response, what: str, codes=(200, 201, 202)):
        good = resp.status_code in codes
        check(good, what, "" if good else body(resp))
        return resp.json() if good and resp.headers.get("content-type", "").startswith("application/json") else None

    # --- project in the backend, connected to the engine (what SiteSetup does) ---
    geom = json.loads((NC01 / "nc01_site_boundary.geojson").read_text(encoding="utf-8"))
    geom = geom["features"][0]["geometry"] if geom.get("type") == "FeatureCollection" else geom
    p = ok(c.post("/api/projects", json={"name": "MOCK NC-01 (workflow e2e)", "description": "Case study NC-01, fictitious design", "projectType": "residential",
            "analysisObjective": json.dumps(["main_concerns", "surface_heat", "shade", "planning_compliance", "compare_alternatives"]),
            "site": {"address": "New Cairo", "city": "Cairo", "country": "Egypt", "latitude": 29.99681, "longitude": 31.4825, "crs": "EPSG:4326",
                     "areaM2": 96000, "boundaryGeoJson": json.dumps(geom)}}), "project created in the backend")
    if not p:
        return 1
    link = ok(c.post(f"/api/projects/{p['id']}/scientific/sync", timeout=120), "project connected to the engine (sync)")
    if not link:
        return 1
    pid = link["scientificProjectId"]
    ok(c.post(f"{W}/projects/{pid}/confirm-location"), "location confirmed")

    # --- inputs ---
    with open(NC01 / "nc01_baseline_plan.geojson", "rb") as f:
        ok(c.post(f"{W}/projects/{pid}/uploads", data={"category": "urban_plan"}, files={"file": ("nc01_baseline_plan.geojson", f)}), "plan uploaded")
    feats = ok(c.get(f"{W}/projects/{pid}/features"), "features listed")
    if feats:
        n = len([x for x in feats.get("features", []) if x.get("active")])
        check(n >= 81, "plan features", f"{n} active")
    with open(NC01 / "nc01_planning_conditions.pdf", "rb") as f:
        ok(c.post(f"{W}/projects/{pid}/uploads", data={"category": "planning_document"}, files={"file": ("nc01_planning_conditions.pdf", f)}), "permit PDF uploaded")
    with open(NC01 / "nc01_unit_rates_TEST_ONLY.csv", "rb") as f:
        ok(c.post(f"{W}/projects/{pid}/uploads", data={"category": "rate_table"}, files={"file": ("nc01_unit_rates_TEST_ONLY.csv", f)}), "test rates uploaded")
    rules = (ok(c.get(f"{W}/projects/{pid}/rules"), "rules listed") or {}).get("rules", [])
    wanted = {"max_building_coverage_pct", "max_height_m", "max_floors", "min_setback_m", "min_green_space_pct", "plot_area_m2"}
    done = set()
    for rl in rules:
        if rl["rule_type"] in wanted and rl["rule_type"] not in done and rl.get("status") == "candidate":
            if c.post(f"{W}/rules/{rl['id']}/decision", json={"decision": "verified"}).status_code == 200:
                done.add(rl["rule_type"])
    check(len(done) >= 5, "rules verified", ", ".join(sorted(done)))

    # --- scenarios ---
    base = ok(c.post(f"{W}/projects/{pid}/scenarios", json={"kind": "baseline"}), "baseline created")
    alt = ok(c.post(f"{W}/projects/{pid}/scenarios", json={"kind": "alternative", "name": "Greener, shaded, height-compliant"}), "alternative created")
    if not (base and alt):
        return 1
    fs = alt["features"]["features"]
    park = next((x for x in fs if "car park" in (x["properties"].get("name") or "").lower()), None)
    block = next((x for x in fs if "N2-3" in (x["properties"].get("name") or "")), None)
    changes = []
    if park:
        changes.append({"op": "remove", "feature_id": park["id"]})
    if block:
        changes.append({"op": "update", "feature_id": block["id"], "properties": {"floors": 4, "height_m": 15}})
    ok(c.patch(f"{W}/scenarios/{alt['id']}", json={"changes": changes}), f"alternative edited ({len(changes)} changes)")
    with open(NC01 / "nc01_alternative_additions.geojson", "rb") as f:
        ok(c.post(f"{W}/scenarios/{alt['id']}/import", files={"file": ("nc01_alternative_additions.geojson", f)}), "garden, trees and canopies added")
    rd = ok(c.post(f"{W}/projects/{pid}/readiness-check", json={"scenario_id": base["id"]}), "readiness check")

    # --- run both designs ---
    t0 = time.time()
    runs = ok(c.post(f"{W}/projects/{pid}/analysis-runs/all-scenarios", json={"config": {}}), "analysis started for all designs")
    if not runs:
        return 1
    ids = [x["id"] for x in runs]
    for _ in range(900):
        st = [c.get(f"{W}/analysis-runs/{i}").json()["run"] for i in ids]
        if all(s["status"] not in ("queued", "running") for s in st):
            break
        time.sleep(2)
    secs = time.time() - t0
    check(all(s["status"] in ("succeeded", "partially_succeeded") for s in st), "analysis finished", f"{secs:.0f} s, {[s['status'] for s in st]}")
    b_run = next(s for s in st if s["scenario_id"] == base["id"])
    a_run = next(s for s in st if s["scenario_id"] == alt["id"])

    def metric(bundle, k):
        m = next((m for m in bundle["metrics"] if m["metric_name"] == k), None)
        return m["value"] if m and m["state"] == "available" else None

    bb = ok(c.get(f"{W}/analysis-runs/{b_run['id']}"), "baseline results")
    ab = ok(c.get(f"{W}/analysis-runs/{a_run['id']}"), "alternative results")
    if bb and ab:
        check(abs((metric(bb, "green_space_pct") or 0) - 11.1) <= 0.15, "baseline green space 11.1 %", str(metric(bb, "green_space_pct")))
        check(abs((metric(ab, "green_space_pct") or 0) - 17.6) <= 0.15, "alternative green space 17.6 %", str(metric(ab, "green_space_pct")))
        fails = [f["title"] for f in bb["findings"] if f.get("category") == "planning"]
        check(any("height" in t.lower() for t in fails) and any("green" in t.lower() for t in fails), "baseline fails height and green space", "; ".join(fails)[:200])
        check(not [f for f in ab["findings"] if f.get("category") == "planning"], "alternative passes the planning checks")
        check(len(bb["hotspots"]) > 0 and len(bb["recommendations"]) > 0, "hotspots and recommendations", f"{len(bb['hotspots'])} hotspots, {len(bb['recommendations'])} recommendations")

    # --- compare, report, ask, dashboard ---
    cmp_ = ok(c.post(f"{W}/projects/{pid}/scenario-comparisons", json={"baseline_id": base["id"], "alternative_ids": [alt["id"]],
              "criteria": [{"metric": "green_space_pct", "weight": 1}, {"metric": "hard_surface_pct", "weight": 1}]}), "comparison")
    if cmp_:
        check(cmp_.get("result", {}).get("comparable") is not False, "designs comparable", str(cmp_.get("result", {}).get("issues") or ""))
    rep = ok(c.post(f"{W}/analysis-runs/{b_run['id']}/reports", json={"comparison_id": cmp_["id"]} if cmp_ else {}, timeout=300), "report built")
    if rep:
        pdf = c.get(f"{W}/reports/{rep['id']}/download?format=pdf", timeout=120)
        check(pdf.status_code == 200 and pdf.content[:4] == b"%PDF", "report PDF downloaded", f"{len(pdf.content)} bytes")
    ask = ok(c.post(f"{W}/analysis-runs/{b_run['id']}/ask", json={"question": "Which permit conditions does the baseline fail?"}, timeout=180), "ask about the results")
    if ask:
        check(bool(ask.get("answer")), "answer returned", f"generated_by={ask.get('generated_by')}")
    ok(c.get(f"{W}/projects/{pid}/project-dashboard"), "project dashboard")

    print(f"\n{sum(results)} of {len(results)} checks passed")
    return 0 if all(results) else 1


if __name__ == "__main__":
    raise SystemExit(main())
