"""Record the full project workflow of case study NC-01 for the online demo (no backend needed).

Signs in as the local test account written by `scripts/e2e_workflow.py --keep-account`, finds its NC-01 project and
saves every response the workspace pages read (through the backend bridge) into `frontend/public/demo/workflow/`,
with `manifest.json` mapping "METHOD /path" to a file. Never writes the account, tokens or keys to the output.

    python scripts/record_demo.py [--api http://localhost:5202]
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import sys
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "frontend" / "public" / "demo" / "workflow"
sys.stdout.reconfigure(encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", default="http://localhost:5202")
    a = ap.parse_args()
    acct = json.loads((ROOT / ".local" / "e2e-account.json").read_text(encoding="utf-8"))
    c = httpx.Client(base_url=a.api, timeout=180)
    tok = c.post("/api/auth/login", json={"email": acct["email"], "password": acct["password"]}).json()["accessToken"]
    c.headers["Authorization"] = f"Bearer {tok}"
    projects = c.get("/api/projects", params={"page": 1, "pageSize": 50}).json()
    items = projects.get("items") or projects.get("data") or projects
    proj = next(p for p in items if "workflow e2e" in p["name"])
    full = c.get(f"/api/projects/{proj['id']}").json()
    pid = full["scientificProjectId"]

    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    manifest: dict[str, dict] = {}
    sizes = 0

    def save(key: str, resp: httpx.Response) -> object:
        nonlocal sizes
        if resp.status_code != 200:
            print(f"skip {key}: {resp.status_code}")
            return None
        ctype = resp.headers.get("content-type", "application/octet-stream").split(";")[0]
        ext = {"application/json": "json", "text/html": "html", "image/png": "png", "application/geo+json": "json",
               "application/pdf": "pdf"}.get(ctype, "bin")
        name = hashlib.sha1(key.encode()).hexdigest()[:16] + "." + ext
        (OUT / name).write_bytes(resp.content)
        sizes += len(resp.content)
        manifest[key] = {"file": name, "type": ctype}
        return resp.json() if ctype.endswith("json") else None

    W = "/api/workflow"
    get = lambda path: save(f"GET {path}", c.get(W + path))  # noqa: E731
    # The .NET project record, with the user-specific fields replaced
    demo_project = {**full, "id": "demo", "name": "MOCK NC-01 · New Cairo (demo)", "ownerId": None, "createdBy": None}
    (OUT / "dotnet_project.json").write_text(json.dumps(demo_project), encoding="utf-8")

    get("/meta")
    for p in ["", "/files", "/features", "/rates", "/rules", "/scenarios", "/analysis-runs", "/scenario-comparisons", "/reports", "/project-dashboard"]:
        get(f"/projects/{pid}{p}")
    scenarios = (c.get(f"{W}/projects/{pid}/scenarios").json())
    scenarios = scenarios.get("scenarios", scenarios) if isinstance(scenarios, dict) else scenarios
    for s in scenarios:
        get(f"/scenarios/{s['id']}")
        save(f"POST /projects/{pid}/readiness-check#{s['id']}", c.post(f"{W}/projects/{pid}/readiness-check", json={"scenario_id": s["id"]}))
    save(f"POST /projects/{pid}/readiness-check#", c.post(f"{W}/projects/{pid}/readiness-check", json={"scenario_id": None}))
    runs = c.get(f"{W}/projects/{pid}/analysis-runs").json()
    runs = runs.get("runs", runs) if isinstance(runs, dict) else runs
    for r in runs:
        if r.get("status") in ("queued", "running"):
            continue
        bundle = get(f"/analysis-runs/{r['id']}")
        get(f"/analysis-runs/{r['id']}/insights")
        for lay in (bundle or {}).get("layers", []):
            get(f"/layers/{lay['id']}/data")
    comps = c.get(f"{W}/projects/{pid}/scenario-comparisons").json()
    comps = comps.get("comparisons", comps) if isinstance(comps, dict) else comps
    for cm in comps:
        get(f"/scenario-comparisons/{cm['id']}")
    reps = c.get(f"{W}/projects/{pid}/reports").json()
    reps = reps.get("reports", reps) if isinstance(reps, dict) else reps
    for rp in reps:
        get(f"/reports/{rp['id']}/download?format=html")
        get(f"/reports/{rp['id']}/download?format=pdf")

    (OUT / "manifest.json").write_text(json.dumps({"pid": pid, "routes": manifest}, indent=0), encoding="utf-8")
    print(f"recorded {len(manifest)} responses, {sizes / 1e6:.1f} MB, project {pid}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
