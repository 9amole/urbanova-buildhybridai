"""End-to-end test of one realistic project (case study NC-01) through the engine service, driven like the backend's
job worker. Expected answers: case_studies/new_cairo_nc01/e2e_expected.json (from CASE_STUDY.md, not from the service).

    URBANOVA_SMOKE_KEY=<service key> python scripts/e2e_project.py --url http://127.0.0.1:8080 \
        --filestore <the service's local FileStore root> --out build/e2e_nc01 [--expect-ai]

Steps, as the product does them: read the CAD drawing (DXF), a person reviews it (names and heights from the labelled
drawing and the heights table), read the planning PDF (and a scanned copy by OCR), a person verifies the rules, analyse
baseline and alternative together, AI answers, what-if, reports in English and Arabic, and the contract's error cases.
Each check prints PASS/FAIL with expected and actual; outputs are saved to --out. The key and request bodies are never
printed. Exit code 0 when every check passes. Needs live data (no URBANOVA_OFFLINE) on the service side.
"""

from __future__ import annotations

import argparse
import csv
import hashlib
import io
import json
import os
import sys
import threading
import time
import uuid
from pathlib import Path

import httpx

ROOT = Path(__file__).resolve().parents[1]
CASE = ROOT / "case_studies" / "new_cairo_nc01"
EXPECTED = json.loads((CASE / "e2e_expected.json").read_text(encoding="utf-8"))
TENANT = "e2e-nc01"
ANALYSE_TIMEOUT_S = 900
ANALYSE_DEADLINE_S = 840  # the service's default URBANOVA_ANALYSE_DEADLINE_S
DEADLINE_MARGIN = 0.75  # a realistic project must leave room for a bigger one, or a slower machine
AI_FALLBACK_REASONS = {"ai_disabled", "ai_quota", "ai_failed", "local_only_unavailable"}


class Run:
    def __init__(self, url: str, key: str, out: Path, filestore: Path | None):
        self.url, self.h, self.out, self.filestore = url, {"X-Service-Key": key}, out, filestore
        self.results: list[tuple[str, bool, str]] = []
        self.ai_answers: list[tuple[str, str | None]] = []  # (route, generated_by)
        out.mkdir(parents=True, exist_ok=True)

    def check(self, name: str, ok, detail: str = "") -> bool:
        self.results.append((name, bool(ok), detail))
        print(f"{'PASS' if ok else 'FAIL'}  {name}  {detail}", flush=True)
        return bool(ok)

    def guarded(self, name: str, fn):
        """One step; a network error, timeout or unexpected answer is a FAIL with its reason, not a crash."""
        try:
            return fn()
        except (httpx.HTTPError, ValueError, KeyError, TypeError, IndexError, OSError) as exc:
            self.check(name, False, f"{type(exc).__name__}: {str(exc)[:240]}")
            return None

    def post(self, route: str, timeout: float = 120, **kw) -> httpx.Response:
        return httpx.post(f"{self.url}/internal/v2/{route}", headers=self.h, timeout=timeout, **kw)

    def save(self, name: str, obj) -> None:
        (self.out / name).write_text(json.dumps(obj, ensure_ascii=False, indent=1), encoding="utf-8")


# ------------------------------------------------------------------ inputs a user uploads
def site() -> dict:
    s = EXPECTED["site"]
    return {"latitude": s["latitude"], "longitude": s["longitude"],
            "boundary": json.loads((CASE / "nc01_site_boundary.geojson").read_text(encoding="utf-8"))}


def labelled_drawing() -> list[dict]:
    return json.loads((CASE / "nc01_baseline_plan.geojson").read_text(encoding="utf-8"))["features"]


def heights_table() -> dict[str, dict]:
    with open(CASE / "nc01_building_heights.csv", encoding="utf-8", newline="") as fh:
        return {r["name"]: {"height_m": float(r["height_m"]), "floors": int(r["floors"])} for r in csv.DictReader(fh)}


def rates() -> list[dict]:
    with open(CASE / "nc01_unit_rates_TEST_ONLY.csv", encoding="utf-8", newline="") as fh:
        return [{"quantity_type": r["quantity_type"], "unit": r["unit"], "rate": float(r["rate"]), "currency": r["currency"],
                 "price_date": r["price_date"], "source": r["source"], "region": r["region"]} for r in csv.DictReader(fh)]


def _centroids_m(features: list[dict]):
    from pyproj import Transformer
    from shapely.geometry import shape
    from shapely.ops import transform

    to_utm = Transformer.from_crs("EPSG:4326", f"EPSG:{EXPECTED['site']['epsg']}", always_xy=True).transform
    return [transform(to_utm, shape(f["geometry"])).centroid for f in features]


# ------------------------------------------------------------------ steps
def step_ready(run: Run) -> None:
    deadline = time.monotonic() + 90
    while True:
        try:
            if httpx.get(f"{run.url}/internal/health", timeout=5).status_code == 200:
                break
        except httpx.HTTPError:
            pass
        if time.monotonic() > deadline:
            raise httpx.ConnectError("the service did not answer /internal/health within 90 s")
        time.sleep(1)
    r = httpx.get(f"{run.url}/internal/ready", headers=run.h, timeout=30)
    run.check("ready", r.status_code == 200, f"{r.status_code} {r.json().get('status')}")


def step_plan(run: Run) -> list[dict] | None:
    """The CAD drawing in, then the review a person does: names from the labelled drawing, heights from the table."""
    exp = EXPECTED["plan_from_dxf"]
    dxf = (CASE / "nc01_baseline_plan.dxf").read_bytes()
    r = run.post("extract-plan", data={"site": json.dumps(site()), "epsg": EXPECTED["site"]["epsg"], "tenant_id": TENANT},
                 files={"file": ("nc01_baseline_plan.dxf", dxf, "application/dxf")})
    if not run.check("extract-plan (DXF) answers 200", r.status_code == 200, str(r.status_code)):
        return None
    body = r.json()
    run.save("extract_plan.json", body)
    s = body["summary"]
    run.check("DXF: feature count", s["features_extracted"] == exp["features"], f"expected {exp['features']}, got {s['features_extracted']}")
    run.check("DXF: features by type", s["by_type"] == exp["by_type"], f"got {s['by_type']}")
    run.check("DXF: nothing outside the site", len(s["quality"]["outside_site"]) == exp["outside_site"], f"{len(s['quality']['outside_site'])} outside")
    run.check("DXF: units confirmed (EPSG given)", s["units_unconfirmed"] is exp["units_unconfirmed"], str(s["units_unconfirmed"]))
    run.check("DXF: buildings flagged as missing heights (filled by the reviewer)",
              len(s["quality"]["buildings_without_height"]) == exp["by_type"]["building"], f"{len(s['quality']['buildings_without_height'])}")

    dxf_feats = [f for f in body["features"]["features"] if f["properties"]["feature_type"] != "site_boundary"]
    labelled = labelled_drawing()
    heights = heights_table()
    c_dxf, c_lab = _centroids_m(dxf_feats), _centroids_m(labelled)
    design, worst, unmatched = [], 0.0, 0
    for f, c in zip(dxf_feats, c_dxf):
        ftype = f["properties"]["feature_type"]
        cands = [(c.distance(cl), i) for i, cl in enumerate(c_lab) if labelled[i]["properties"].get("feature_type") == ftype]
        if not cands:
            unmatched += 1
            continue
        dist, i = min(cands)
        worst = max(worst, dist)
        props = dict(labelled[i]["properties"])
        if ftype == "building":
            props.update(heights[props["name"]])  # the heights table, as the case study says (DXF has no heights)
        design.append({"type": "Feature", "geometry": f["geometry"], "properties": props})
    run.check("DXF: every shape matches the labelled drawing in place and type",
              unmatched == 0 and worst <= exp["match_to_labelled_drawing_m"], f"unmatched {unmatched}, worst offset {worst:.3f} m")
    run.check("heights table agrees with the labelled drawing",
              all(heights[f["properties"]["name"]]["height_m"] == f["properties"]["height_m"]
                  for f in labelled if f["properties"].get("feature_type") == "building"), f"{len(heights)} buildings")
    return design


def step_alternative(run: Run, baseline: list[dict]) -> list[dict] | None:
    """The edits a user makes to get the alternative; the additions file goes through extract-plan first."""
    exp = EXPECTED["alternative_edits"]
    adds = (CASE / exp["add_file"]).read_bytes()
    r = run.post("extract-plan", data={"site": json.dumps(site()), "tenant_id": TENANT},
                 files={"file": (exp["add_file"], adds, "application/geo+json")})
    original = json.loads(adds)["features"]
    if not run.check("extract-plan (GeoJSON additions) answers 200", r.status_code == 200, str(r.status_code)):
        return None
    got = r.json()["summary"]
    want_types = {}
    for f in original:
        want_types[f["properties"]["feature_type"]] = want_types.get(f["properties"]["feature_type"], 0) + 1
    run.check("additions: every feature read with its type", got["by_type"] == want_types, f"got {got['by_type']}")
    alt = []
    for f in baseline:
        p = f["properties"]
        if p.get("name") in exp["remove"]:
            continue
        g = {"type": "Feature", "geometry": f["geometry"], "properties": dict(p)}
        g["properties"].update(exp["change"].get(p.get("name"), {}))
        alt.append(g)
    alt += original
    run.check("alternative: feature count after the edits", len(alt) == exp["features_after"], f"expected {exp['features_after']}, got {len(alt)}")
    return alt


def _verify(cands: list[dict], document: str) -> tuple[dict, list[dict]]:
    want = EXPECTED["rules_from_pdf"]["to_verify"]
    found = {c["rule_type"]: c for c in cands if c["rule_type"] in want and c.get("value") is not None}
    verified = [{"rule_type": t, "value": c["value"], "source": {"document": document, "page": c["page"], "text": c["exact_text"]}}
                for t, c in found.items() if c["value"] == want[t]]
    return found, verified


def step_rules(run: Run) -> dict | None:
    want = EXPECTED["rules_from_pdf"]
    pdf = (CASE / "nc01_planning_conditions.pdf").read_bytes()
    r = run.post("extract-rules", data={"tenant_id": TENANT}, files={"file": ("nc01_planning_conditions.pdf", pdf, "application/pdf")})
    if not run.check("extract-rules (text PDF) answers 200", r.status_code == 200, str(r.status_code)):
        return None
    body = r.json()
    run.save("extract_rules.json", body)
    found, verified = _verify(body["candidates"], "nc01_planning_conditions.pdf (FICTITIOUS)")
    for t, v in want["to_verify"].items():
        c = found.get(t)
        run.check(f"rule found: {t} = {v}", c is not None and c["value"] == v and c.get("page") and c.get("exact_text"),
                  f"got {c['value']!r} p{c['page']} '{c['exact_text'][:60]}'" if c else "not found")
    other = {c["rule_type"] for c in body["candidates"]}
    run.check("other conditions found too", set(want["also_found"]) <= other, f"{sorted(other - set(want['to_verify']))}")
    run.check("nothing left unread", not body["pages_not_read"], f"pages_not_read {body['pages_not_read']}")

    sys.path.insert(0, str(ROOT / "scripts"))
    from eval_ocr import as_scan

    r = run.post("extract-rules", data={"tenant_id": TENANT}, files={"file": ("nc01_scan.pdf", as_scan(pdf), "application/pdf")})
    if run.check("extract-rules (scanned copy) answers 200", r.status_code == 200, str(r.status_code)):
        sb = r.json()
        run.save("extract_rules_scan.json", sb)
        s_found, _ = _verify(sb["candidates"], "scan")
        wrong = {t: c["value"] for t, c in s_found.items() if c["value"] != want["to_verify"][t]}
        missing = sorted(set(want["to_verify"]) - set(s_found))
        run.check("scan: pages read by OCR", bool(sb["pages_read_by_ocr"]), f"{sb['pages_read_by_ocr']}")
        run.check("scan: OCR finds the rules with the same values (none wrong, at most 2 missed)",
                  not wrong and len(missing) <= 2, f"wrong {wrong}, missed {missing}, all low confidence: "
                  f"{all(c['confidence'] == 'low' for c in sb['candidates'])}")
    return {"verified": verified, "unverified_count": max(0, len(body["candidates"]) - len(verified))}


def _metric(design: dict, name: str):
    return next((m["value"] for m in design["metrics"] if m["metric_name"] == name), None)


def step_analyse(run: Run, baseline: list[dict], alternative: list[dict], rules: dict) -> tuple[dict, dict] | tuple[None, None]:
    job = str(uuid.uuid4())
    request = {
        "contract_version": "2.0", "request_id": f"e2e-nc01-{job[:8]}", "site": site(),
        "objectives": ["main_concerns", "surface_heat", "shade", "planning_compliance", "compare_alternatives"],
        "designs": [{"id": "baseline", "name": "NC-01 baseline (MOCK)", "kind": "baseline",
                     "features": {"type": "FeatureCollection", "features": baseline}},
                    {"id": "alternative", "name": "NC-01 alternative (MOCK)", "kind": "alternative",
                     "features": {"type": "FeatureCollection", "features": alternative}}],
        "rules": rules, "rates": rates(), "settings": {},
        "compare": {"baseline_id": "baseline", "alternative_ids": ["alternative"]},
    }
    env = {"job_id": job, "tenant_id": TENANT, "output_prefix": f"tenants/{TENANT}/jobs/{job}", "request": request}

    bad = json.loads(json.dumps(env))
    bad["job_id"] = str(uuid.uuid4())
    bad["request"]["rules"]["verified"][0]["value"] = "not a number"
    r = run.post("analyse", json=bad, timeout=60)
    locs = [d.get("loc") for d in (r.json().get("error", {}).get("details") or [])] if r.status_code == 422 else []
    run.check("a rule with a bad value gives 422 pointing at the field", r.status_code == 422 and any("rules" in map(str, l or []) for l in locs),
              f"{r.status_code} {locs[:2]}")

    box: dict = {}
    th = threading.Thread(target=lambda: box.update(r=run.post("analyse", json=env, timeout=ANALYSE_TIMEOUT_S)), daemon=True)
    t0 = time.monotonic()
    th.start()
    time.sleep(3)
    r2 = run.post("analyse", json=env, timeout=60)
    run.check("the same job_id while it runs gives 409", r2.status_code == 409, str(r2.status_code))
    th.join(ANALYSE_TIMEOUT_S + 30)
    r = box.get("r")
    if not run.check("analyse answers 200", r is not None and r.status_code == 200,
                     f"{getattr(r, 'status_code', 'no answer')} in {time.monotonic() - t0:.0f} s {_error_details(r)}"):
        return None, None
    body = r.json()
    run.save("analyse_response.json", body)
    total = (body.get("timings") or {}).get("total_s") or 0
    slowest = max(((body.get("timings") or {}).get("modules") or {"none": 0}).items(), key=lambda kv: kv[1])
    run.check(f"analyse finishes with a safety margin (≤ {DEADLINE_MARGIN:.0%} of the {ANALYSE_DEADLINE_S} s deadline)",
              total <= DEADLINE_MARGIN * ANALYSE_DEADLINE_S, f"{total:.0f} s; slowest module {slowest[0]} {slowest[1]:.0f} s")
    res = body["result"]
    run.check("result status", res["status"] in ("succeeded", "partially_succeeded"), res["status"])
    by_id = {d["design_id"]: d for d in res["designs"]}
    tol = EXPECTED["design_metrics"]["tol"]
    for did in ("baseline", "alternative"):
        d = by_id[did]
        unexplained = [m for m, v in d["modules"].items() if v["status"] not in ("completed", "skipped")
                       and not (v.get("reason") or v.get("warnings") or v.get("limitations"))]
        run.check(f"{did}: every incomplete module says why", not unexplained,
                  f"{ {m: v['status'] for m, v in d['modules'].items() if v['status'] != 'completed'} }")
        for name, want in EXPECTED["design_metrics"][did].items():
            got = _metric(d, name)
            run.check(f"{did}: {name}", got is not None and abs(got - want) <= tol, f"expected {want}, got {got}")
        checks = {c["rule_type"]: c["status"] for c in d["modules"]["planning_compliance"]["details"]["checks"]}
        for rule, want in EXPECTED["planning_checks"][did].items():
            run.check(f"{did}: planning check {rule}", checks.get(rule) == want, f"expected {want}, got {checks.get(rule)}")
    for name, (lo, hi) in EXPECTED["site_conditions_ranges"].items():
        got = _metric(by_id["baseline"], name)
        run.check(f"site (live data): {name}", got is not None and lo <= got <= hi, f"expected {lo}–{hi}, got {got}")
    costs = json.dumps(res["comparison"].get("costs"))
    run.check("costs priced only from the XTS test rates", '"XTS"' in costs and "TEST VALUES" in costs and '"EGP"' not in costs,
              "currency XTS, source TEST VALUES")
    run.check("datasets and provider requests recorded", res["datasets"] and res["provider_requests"],
              f"{len(res['datasets'])} datasets, {len(res['provider_requests'])} provider requests")
    files = body["files"]
    run.check("analysis files listed with sha256", files and all(len(f["sha256"]) == 64 for f in files), f"{len(files)} files")
    if run.filestore:
        run.check("analysis files on the FileStore match their sha256", _files_match(run, env["output_prefix"], files), "")
    return env, res


def _error_details(r: httpx.Response | None) -> str:
    """The error code and field locations of a refused call (never the request body)."""
    try:
        err = r.json().get("error") or {}
    except (AttributeError, ValueError):
        return ""
    return f"{err.get('code')}: " + "; ".join(f"{'.'.join(map(str, d.get('loc') or []))} {d.get('msg', '')[:80]}"
                                               for d in (err.get("details") or [])[:4])


def _files_match(run: Run, prefix: str, files: list[dict]) -> bool:
    for f in files:
        p = run.filestore / prefix / f["path"]
        if not p.is_file() or hashlib.sha256(p.read_bytes()).hexdigest() != f["sha256"]:
            return False
    return True


def _ai_ok(run: Run, name: str, r: httpx.Response, expect_ai: bool) -> dict | None:
    """Each AI answer is either AI or a fallback with a stated reason. With --expect-ai (a provider key on the service),
    no request may be refused for its size: that is the engine's job (evidence.PACK_BUDGET_CHARS). A free tier's
    per-minute quota and a model's mistakes caught by the validator are outside the engine, so a stated fallback for
    those still passes; step_ai then requires at least one accepted AI answer on the project."""
    if not run.check(f"{name} answers 200", r.status_code == 200, str(r.status_code)):
        return None
    b = r.json()
    gen, why = b.get("generated_by"), b.get("fallback_reason")
    run.ai_answers.append((name, gen))
    run.check(f"{name}: AI or a stated fallback", gen == "ai" or (gen == "fallback" and why in AI_FALLBACK_REASONS),
              f"generated_by {gen}, fallback_reason {why}")
    if expect_ai:
        attempts = b.get("attempts") or []  # only insights reports its attempts
        too_large = [a["model"] for a in attempts if "413" in str(a.get("detail"))]
        run.check(f"{name}: not refused for its size by every model", not attempts or len(too_large) < len(attempts),
                  f"refused for size by {too_large or 'none'} of {len(attempts)} attempts")
    return b


def step_ai(run: Run, env: dict, res: dict, expect_ai: bool) -> dict | None:
    base = {"tenant_id": TENANT, "user_id": "e2e-user", "result": res, "design_id": "baseline",
            "ai_allowed": expect_ai, "local_only": False}
    ins = _ai_ok(run, "ai/insights", run.post("ai/insights", json=base), expect_ai)
    if ins:
        run.save("insights.json", ins)
    ask = _ai_ok(run, "ai/ask", run.post("ai/ask", json={**base, "question": "Which permit conditions does the baseline fail?"}), expect_ai)
    if ask:
        run.check("ai/ask gives an answer", bool(ask.get("answer")), f"{len(ask.get('answer') or '')} characters")
    chat = {**base, "question": "How much green space does the baseline have?", "history": [], "site_name": "MOCK NC-01"}
    _ai_ok(run, "ai/chat", run.post("ai/chat", json=chat), expect_ai)
    parse = {"tenant_id": TENANT, "user_id": "e2e-user", "mode": "parse", "text": "add trees along the south edge",
             "hotspot_numbers": [], "ai_allowed": expect_ai, "local_only": False}
    p = _ai_ok(run, "ai/what-if parse", run.post("ai/what-if", json=parse), expect_ai)
    change = (p or {}).get("request") or {"action": "add_trees", "target": {"edge": "south", "depth_m": 15}, "amount": 9}
    baseline = env["request"]["designs"][0]["features"]
    r = run.post("ai/what-if", json={"tenant_id": TENANT, "user_id": "e2e-user", "mode": "apply", "design": baseline,
                                     "site": env["request"]["site"], "request": change, "hotspots": None})
    if run.check("ai/what-if apply answers 200", r.status_code == 200, str(r.status_code)):
        a = r.json()
        added = len(a["features"]["features"]) - len(baseline["features"])
        run.check("what-if apply adds features to a copy of the design", added > 0 and a.get("changes"),
                  f"{added} features added: {a.get('description', '')[:80]}")
    if expect_ai:
        got_ai = [n for n, g in run.ai_answers if g == "ai"]
        run.check("at least one AI answer accepted on this project", got_ai,
                  f"AI: {got_ai or 'none'}; fallback: {[n for n, g in run.ai_answers if g != 'ai']}")
    return ins


def step_reports(run: Run, env: dict, res: dict, insights: dict | None) -> None:
    from pypdf import PdfReader

    for lang in ("en", "ar"):
        prefix = f"tenants/{TENANT}/jobs/{env['job_id']}/report"  # the contract's fixed shape; checked right after each call
        body = {"tenant_id": TENANT, "result": res, "request": env["request"], "design_id": "baseline", "lang": lang,
                "project": {"name": "MOCK NC-01 (fictitious design)", "location_label": "New Cairo, Egypt", "prepared_for": None},
                "output_prefix": prefix}
        if insights:
            body["insights"] = insights
        r = run.post("report", json=body)
        pdf_name = "report.pdf" if lang == "en" else "report_ar.pdf"
        files = r.json().get("files", []) if r.status_code == 200 else []
        if not run.check(f"report ({lang}) answers 200 with the PDF", r.status_code == 200 and any(f["path"] == pdf_name for f in files),
                         f"{r.status_code}, {len(files)} files"):
            continue
        if not run.filestore:
            continue
        run.check(f"report ({lang}) files on the FileStore match their sha256", _files_match(run, prefix, files), "")
        pdf = (run.filestore / prefix / pdf_name).read_bytes()
        (run.out / f"nc01_{pdf_name}").write_bytes(pdf)
        reader = PdfReader(io.BytesIO(pdf))
        run.check(f"report ({lang}) has several pages", len(reader.pages) > 1, f"{len(reader.pages)} pages")
        if lang == "en":
            text = " ".join((pg.extract_text() or "") for pg in reader.pages).lower()
            named = [w for w in ("height", "green space", "floors") if w in text]
            run.check("English report names the failed conditions", len(named) == 3 and "does not meet" in text, f"found {named}")


def step_wrong_key(run: Run) -> None:
    r = httpx.get(f"{run.url}/internal/ready", headers={"X-Service-Key": "wrong-" + "x" * 32}, timeout=10)
    run.check("a wrong key gives 401", r.status_code == 401, str(r.status_code))


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--url", default="http://127.0.0.1:8080")
    ap.add_argument("--filestore", type=Path, help="the service's local FileStore root, to read and check the stored files")
    ap.add_argument("--out", type=Path, default=ROOT / "build" / "e2e_nc01")
    ap.add_argument("--expect-ai", action="store_true", help="require real AI answers (a provider key is set on the service)")
    args = ap.parse_args()
    # Check names and values contain ≤, – and °; a Windows console (cp1252) cannot print every one of them.
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    key = os.environ.get("URBANOVA_SMOKE_KEY", "")
    if len(key) < 32:
        print("set URBANOVA_SMOKE_KEY to the service key (32+ characters)", file=sys.stderr)
        return 2
    run = Run(args.url.rstrip("/"), key, args.out, args.filestore)
    run.guarded("service up", lambda: step_ready(run))
    baseline = run.guarded("plan", lambda: step_plan(run))
    alternative = run.guarded("alternative", lambda: step_alternative(run, baseline)) if baseline else None
    rules = run.guarded("rules", lambda: step_rules(run))
    env = res = None
    if baseline and alternative and rules:
        env, res = run.guarded("analyse", lambda: step_analyse(run, baseline, alternative, rules)) or (None, None)
    if res:
        insights = run.guarded("ai", lambda: step_ai(run, env, res, args.expect_ai))
        run.guarded("reports", lambda: step_reports(run, env, res, insights))
    run.guarded("wrong key", lambda: step_wrong_key(run))
    failed = [n for n, ok, _ in run.results if not ok]
    summary = f"e2e NC-01: {len(run.results) - len(failed)}/{len(run.results)} checks passed"
    (run.out / "checks.txt").write_text("\n".join(f"{'PASS' if ok else 'FAIL'}  {n}  {d}" for n, ok, d in run.results) + f"\n{summary}\n",
                                        encoding="utf-8")
    print(summary)
    return 1 if failed or not run.results else 0


if __name__ == "__main__":
    sys.exit(main())
