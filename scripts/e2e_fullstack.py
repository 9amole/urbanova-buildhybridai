"""End-to-end check of the competition stack: .NET API (engine workspace) -> S20 engine, on case study NC-01.

Plays the React app: sign up (dev email file-drop), create the NC-01 project, upload the plan (DXF, then the GeoJSON
designs with heights), read the permit with the engine, verify the rules, analyse baseline + alternative, build the
English report and download it. Prints one line per check; never prints keys, tokens or passwords.

    python scripts/e2e_fullstack.py [--api http://localhost:5202]
"""
from __future__ import annotations

import argparse
import hashlib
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

results: list[tuple[bool, str]] = []


def check(ok: bool, what: str, detail: str = "") -> bool:
    results.append((bool(ok), what))
    print(f"{'PASS' if ok else 'FAIL'}  {what}{f'  ({detail})' if detail else ''}", flush=True)
    return bool(ok)


def problem(r: httpx.Response) -> str:
    try:
        j = r.json()
        return f"{r.status_code} {j.get('code') or ''} {j.get('title') or ''} {str(j.get('detail') or '')[:200]}"
    except Exception:
        return f"{r.status_code} {r.text[:200]}"


def otp_for(email: str, since: float, timeout: float = 20) -> str | None:
    end = time.time() + timeout
    while time.time() < end:
        for f in sorted(MAIL.glob("*"), key=lambda p: p.stat().st_mtime, reverse=True) if MAIL.exists() else []:
            if f.stat().st_mtime < since - 1:
                continue
            text = f.read_text(encoding="utf-8", errors="replace")
            if email.lower() in text.lower():
                m = re.search(r"\b(\d{6})\b", text)
                if m:
                    return m.group(1)
        time.sleep(0.5)
    return None


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", default="http://localhost:5202")
    a = ap.parse_args()
    c = httpx.Client(base_url=a.api, timeout=60)

    # --- account (local dev only; random each run) ---
    email = f"e2e-{secrets.token_hex(4)}@example.com"
    password = "E2e!" + secrets.token_urlsafe(12)
    since = time.time()
    r = c.post("/api/auth/register-with-company", json={
        "fullName": "E2E Planner", "email": email, "password": password, "confirmPassword": password,
        "phoneNumber": "+201000000000", "role": "Project Manager",
        "company": {"name": f"E2E Studio {secrets.token_hex(3)}", "companyType": "Urban Planning Firm", "companySize": "1-10",
                    "industry": "Urban Planning", "country": "Egypt", "city": "Cairo", "address": "New Cairo", "website": "https://example.com"}})
    if not check(r.status_code in (200, 201, 202), "sign up", problem(r) if r.status_code >= 300 else ""):
        return 1
    code = otp_for(email, since)
    if not check(code is not None, "verification code delivered (dev file-drop)"):
        return 1
    r = c.post("/api/auth/verify-email/otp", json={"email": email, "code": code})
    check(r.status_code < 300, "email verified", problem(r) if r.status_code >= 300 else "")
    r = c.post("/api/auth/login", json={"email": email, "password": password})
    if not check(r.status_code == 200 and r.json().get("accessToken"), "login", problem(r) if r.status_code != 200 else ""):
        return 1
    c.headers["Authorization"] = f"Bearer {r.json()['accessToken']}"

    # --- project with the NC-01 site ---
    boundary = json.loads((NC01 / "nc01_site_boundary.geojson").read_text(encoding="utf-8"))
    geom = boundary["features"][0]["geometry"] if boundary.get("type") == "FeatureCollection" else boundary
    r = c.post("/api/projects", json={"name": "MOCK NC-01 (e2e)", "description": "Case study NC-01, fictitious design",
               "projectType": "Residential", "analysisObjective": "Urban Heat Island Reduction",
               "site": {"address": "New Cairo, 5th Settlement", "city": "Cairo", "country": "Egypt", "latitude": 29.99681,
                        "longitude": 31.4825, "crs": "EPSG:4326", "areaM2": 96000, "boundaryGeoJson": json.dumps(geom)}})
    if not check(r.status_code in (200, 201), "project created", problem(r) if r.status_code >= 300 else ""):
        return 1
    pid = r.json()["id"]
    E = f"/api/projects/{pid}/engine"

    r = c.get(E)
    check(r.status_code == 200 and r.json().get("engineReady") is True, "engine ready through the API", problem(r) if r.status_code != 200 else f"engineReady={r.json().get('engineReady')}")

    # --- plan: the DXF (as an engineer's CAD file), then the designs with heights ---
    with open(NC01 / "nc01_baseline_plan.dxf", "rb") as f:
        r = c.post(f"{E}/plan", files={"file": ("nc01_baseline_plan.dxf", f, "application/dxf")}, data={"epsg": "32636", "design": "baseline"}, timeout=180)
    if check(r.status_code == 200, "DXF read by the engine", problem(r) if r.status_code != 200 else ""):
        base = next(d for d in r.json()["designs"] if d["id"] == "baseline")
        n = len(base["features"]["features"])
        check(n >= 81, "DXF features", f"{n} features, {base.get('summary', {}).get('by_type')}")
    for design, name in (("baseline", "nc01_baseline_plan.geojson"), ("alternative", "nc01_alternative_full.geojson")):
        with open(NC01 / name, "rb") as f:
            r = c.post(f"{E}/plan", files={"file": (name, f, "application/geo+json")}, data={"design": design}, timeout=180)
        check(r.status_code == 200 and any(d["id"] == design for d in r.json().get("designs", [])), f"{design} design (GeoJSON with heights)", problem(r) if r.status_code != 200 else "")

    # --- rules: the engine reads the permit; the planner verifies the six ---
    with open(NC01 / "nc01_planning_conditions.pdf", "rb") as f:
        r = c.post(f"{E}/rules/extract", files={"file": ("nc01_planning_conditions.pdf", f, "application/pdf")}, timeout=180)
    if check(r.status_code == 200, "permit read by the engine", problem(r) if r.status_code != 200 else ""):
        rules = r.json()["rules"]
        types = sorted({x["ruleType"] for x in rules})
        check({"max_building_coverage_pct", "max_height_m", "max_floors", "min_setback_m", "min_green_space_pct"} <= set(types), "expected rule types found", ", ".join(types))
        seen, verified = set(), []
        for x in rules:
            if x["ruleType"] not in seen and x.get("value") is not None:
                seen.add(x["ruleType"]); verified.append({**x, "status": "verified"})
            else:
                verified.append({**x, "status": "rejected"})
        r = c.put(f"{E}/rules", json={"rules": verified})
        check(r.status_code == 200 and sum(x["status"] == "verified" for x in r.json()["rules"]) == len(seen), "rules verified", problem(r) if r.status_code != 200 else f"{len(seen)} verified")
    r = c.put(f"{E}/rules", json={"rules": [{"id": "bad", "ruleType": "not_a_rule", "value": 1, "status": "verified"}]})
    check(r.status_code == 422 or r.status_code == 400, "unknown rule type rejected", str(r.status_code))
    if r.status_code < 300:  # restore if the bad list was accepted
        c.put(f"{E}/rules", json={"rules": verified})

    # --- analyse ---
    t0 = time.time()
    r = c.post(f"{E}/analyse", json={}, timeout=16 * 60)
    secs = time.time() - t0
    if check(r.status_code == 200 and r.json().get("lastRun"), "analysis", problem(r) if r.status_code != 200 else f"{secs:.0f} s, {r.json()['lastRun'].get('status')}"):
        res = r.json()["lastRun"]["response"]["result"]
        by = {d["design_id"]: d for d in res["designs"]}
        def metric(d, k):
            m = next((m for m in by[d]["metrics"] if m["metric_name"] == k), None)
            return m["value"] if m and m["state"] == "available" else None
        g0, g1 = metric("baseline", "green_space_pct"), metric("alternative", "green_space_pct")
        check(g0 is not None and abs(g0 - 11.1) <= 0.1, "baseline green space 11.1 %", str(g0))
        check(g1 is not None and abs(g1 - 17.6) <= 0.1, "alternative green space 17.6 %", str(g1))
        fails = [f["title"] for f in by["baseline"]["findings"] if f["category"] == "planning"]
        check(any("height" in t.lower() for t in fails) and any("green" in t.lower() for t in fails), "baseline fails height and green space", "; ".join(fails)[:200])
        check(not [f for f in by["alternative"]["findings"] if f["category"] == "planning"], "alternative passes the planning checks")
        check(secs < 0.75 * 840, "within 75 % of the 840 s deadline", f"{secs:.0f} s")

    # --- report ---
    r = c.post(f"{E}/report", json={"lang": "en"}, timeout=180)
    if check(r.status_code == 200 and (r.json().get("reports") or {}).get("en"), "English report built", problem(r) if r.status_code != 200 else ""):
        meta = r.json()["reports"]["en"]
        r = c.get(f"{E}/report/en", timeout=120)
        ok = r.status_code == 200 and r.content[:4] == b"%PDF" and hashlib.sha256(r.content).hexdigest() == meta.get("sha256")
        check(ok, "report PDF downloaded and matches its sha256", f"{len(r.content)} bytes")
        out = ROOT / ".local" / "e2e_report_en.pdf"; out.write_bytes(r.content)

    # --- ownership ---
    r = httpx.get(f"{a.api}{E}", timeout=30)
    check(r.status_code == 401, "no token -> 401", str(r.status_code))

    passed = sum(ok for ok, _ in results)
    print(f"\n{passed} of {len(results)} checks passed")
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    raise SystemExit(main())
