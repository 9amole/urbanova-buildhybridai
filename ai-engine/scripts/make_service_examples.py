"""Build examples/service/ (contract 2.0) from real code: one request and response per endpoint, plus errors and probes.

    .venv/Scripts/python scripts/make_service_examples.py            (runs the two analyses with live data, a few minutes)
    .venv/Scripts/python scripts/make_service_examples.py --offline  (keeps the existing analyse responses, redoes the rest)

* analyse: the synthetic sample site (examples/engine_request_sample.json) and the MOCK New Cairo NC-01 case study,
  run through engine.analyse (live satellite and climate data). files[] lists the real output files with size and sha256.
* extract-plan: the NC-01 DXF; extract-rules: the sample planning conditions PDF. AI examples use ai_allowed false, so they
  are the automatic (rule-based) answers and do not change from run to run.
* Errors come from the mock service itself (auth, size, file type, request checks), so they show the real error shape.
* report: placeholder file list (bytes 0) until S20 Step 6 builds the report endpoint.
All data is synthetic or fictitious; rates are TEST ONLY (XTS).
"""

from __future__ import annotations

import csv
import hashlib
import json
import shutil
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))

from urbanova import engine  # noqa: E402
from urbanova.service import handlers  # noqa: E402
from urbanova.service.errors import body as error_body  # noqa: E402
from urbanova.service.models import (AnalyseRequest, AskRequest, ChatRequest, InsightsRequest, WhatIfApplyRequest,  # noqa: E402
                                     WhatIfParseRequest)

OUT = ROOT / "examples" / "service"
CASE = ROOT / "case_studies" / "new_cairo_nc01"
TENANT = "example-tenant"
JOB_SAMPLE = "6f1c1b2a-0000-4000-8000-000000000001"
JOB_NC01 = "6f1c1b2a-0000-4000-8000-000000000002"
JOB_REPORT = "6f1c1b2a-0000-4000-8000-000000000003"
REQ_ID = "example-request-id"
EXAMPLE_KEY = "example-service-key-not-a-secret-000000"


COMPACT_ABOVE = 256 * 1024  # bytes: full analysis results are written without indentation (23 MB → 9 MB in total)


def write(name: str, data) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    compact = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
    text = compact if len(compact.encode()) > COMPACT_ABOVE else json.dumps(data, indent=2, ensure_ascii=False)
    (OUT / name).write_text(text + "\n", encoding="utf-8")
    print("wrote", name)


def read(name: str):
    try:
        return json.loads((OUT / name).read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise SystemExit(f"Missing example {name}: run this script without --offline first.")
    except (OSError, ValueError) as exc:
        raise SystemExit(f"Could not read example {name}: {exc}")


# ------------------------------------------------------------------ requests
def sample_request() -> dict:
    req = json.loads((ROOT / "examples" / "engine_request_sample.json").read_text(encoding="utf-8"))
    return {**req, "contract_version": "2.0"}


def nc01_request() -> dict:
    boundary = json.loads((CASE / "nc01_site_boundary.geojson").read_text(encoding="utf-8"))
    base = json.loads((CASE / "nc01_baseline_plan.geojson").read_text(encoding="utf-8"))
    alt = json.loads((CASE / "nc01_alternative_full.geojson").read_text(encoding="utf-8"))
    with open(CASE / "nc01_unit_rates_TEST_ONLY.csv", encoding="utf-8") as fh:
        rates = [{"quantity_type": r["quantity_type"], "unit": r["unit"], "rate": float(r["rate"]), "currency": r["currency"],
                  "price_date": r["price_date"], "source": r["source"], "region": r.get("region") or None} for r in csv.DictReader(fh)]
    from shapely.geometry import shape

    geom = boundary["features"][0]["geometry"] if boundary.get("type") == "FeatureCollection" else boundary.get("geometry", boundary)
    c = shape(geom).centroid
    # Rules: the candidates read from the NC-01 letter, one per type, as a reviewer would verify them (fictitious letter).
    pdf = CASE / "nc01_planning_conditions.pdf"
    cands = engine.extract_rules(pdf.name, pdf.read_bytes())["candidates"]
    verified, seen = [], set()
    for k in cands:
        if k["rule_type"] in seen or k.get("value") is None or k["confidence"] == "low":
            continue
        seen.add(k["rule_type"])
        verified.append({"rule_type": k["rule_type"], "value": k["value"],
                         "source": {"document": "nc01_planning_conditions.pdf (FICTITIOUS)", "page": k.get("page"), "text": k.get("exact_text")}})
    return {"contract_version": "2.0", "request_id": "example-nc01", "site": {"latitude": round(c.y, 6), "longitude": round(c.x, 6), "boundary": boundary},
            "objectives": ["main_concerns", "surface_heat", "shade", "planning_compliance", "compare_alternatives"],
            "designs": [{"id": "baseline", "name": "NC-01 baseline (MOCK)", "kind": "baseline", "features": {"type": "FeatureCollection", "features": base["features"]}},
                        {"id": "alternative", "name": "NC-01 alternative (MOCK)", "kind": "alternative", "features": {"type": "FeatureCollection", "features": alt["features"]}}],
            "rules": {"verified": verified, "unverified_count": max(0, len(cands) - len(verified))}, "rates": rates, "settings": {},
            "compare": {"baseline_id": "baseline", "alternative_ids": ["alternative"]}}


def envelope(job: str, request: dict) -> dict:
    return {"job_id": job, "tenant_id": TENANT, "output_prefix": f"tenants/{TENANT}/jobs/{job}", "request": request}


# ------------------------------------------------------------------ examples
def analyse_examples(offline: bool) -> None:
    for tag, job, req in (("sample_site", JOB_SAMPLE, sample_request()), ("nc01", JOB_NC01, nc01_request())):
        env = envelope(job, req)
        engine.validate_request(req)
        write(f"analyse.request.{tag}.json", env)
        if offline and (OUT / f"analyse.response.{tag}.json").exists():
            write(f"analyse.response.{tag}.json", read(f"analyse.response.{tag}.json"))  # same content, current formatting
            print(f"kept analyse.response.{tag}.json (offline)")
            continue
        tmp = Path(tempfile.mkdtemp(prefix=f"urbanova_example_{tag}_"))
        try:
            write(f"analyse.response.{tag}.json", handlers.analyse_into(AnalyseRequest.model_validate(env), tmp))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)
    bad = envelope(JOB_SAMPLE, {**sample_request(), "site": {"latitude": 95, "longitude": 31.85}})
    write("analyse.request.invalid.json", bad)


def extract_examples() -> None:
    dxf, site = CASE / "nc01_baseline_plan.dxf", read("analyse.request.nc01.json")["request"]["site"]
    write("extract_plan.request.json", {"_multipart": "multipart/form-data fields; 'file' is the drawing itself",
                                        "file": f"case_studies/new_cairo_nc01/{dxf.name}", "site": json.dumps(site), "epsg": "32636", "tenant_id": TENANT})
    write("extract_plan.response.json", engine.extract_plan(dxf.name, dxf.read_bytes(), site, "32636"))
    pdf = ROOT / "samples" / "sample_planning_conditions.pdf"
    write("extract_rules.request.json", {"_multipart": "multipart/form-data fields; 'file' is the PDF itself",
                                         "file": "samples/sample_planning_conditions.pdf", "tenant_id": TENANT})
    from urbanova.service import jobs

    write("extract_rules.response.json", engine.extract_rules(pdf.name, pdf.read_bytes(), max_seconds=jobs.extract_ocr_s()))  # as the live route calls it


def ai_examples() -> None:
    result = read("analyse.response.sample_site.json")["result"]
    common = {"tenant_id": TENANT, "user_id": "example-user", "result": result, "design_id": "baseline", "ai_allowed": False, "local_only": False}
    cases = [
        ("ai_insights", InsightsRequest, handlers.insights, common),
        ("ai_ask", AskRequest, handlers.ask, {**common, "question": "Which hotspot should be addressed first, and why?"}),
        ("ai_chat", ChatRequest, handlers.chat, {**common, "question": "How large is hotspot 1?", "history": [], "site_name": "Sample site"}),
    ]
    for name, model, fn, req in cases:
        write(f"{name}.request.json", req)
        write(f"{name}.response.json", fn(model.model_validate(req)))
    other = {**common, "question": "What are the hotspots at the Smart Village site in Giza?", "history": [], "site_name": "Sample site"}
    write("ai_chat.request.other_site.json", other)
    write("ai_chat.response.other_site.json", handlers.chat(ChatRequest.model_validate(other)))
    parse = {"tenant_id": TENANT, "user_id": "example-user", "mode": "parse", "text": "add trees along the south edge", "hotspot_numbers": [1, 2],
             "ai_allowed": False, "local_only": False}
    write("ai_what_if.parse.request.json", parse)
    write("ai_what_if.parse.response.json", handlers.what_if_parse(WhatIfParseRequest.model_validate(parse)))
    sreq = sample_request()
    apply = {"tenant_id": TENANT, "user_id": "example-user", "mode": "apply", "design": sreq["designs"][0]["features"], "site": sreq["site"],
             "request": {"action": "add_trees", "target": {"edge": "south", "depth_m": 15}, "amount": 9}, "hotspots": None}
    write("ai_what_if.apply.request.json", apply)
    write("ai_what_if.apply.response.json", handlers.what_if_apply(WhatIfApplyRequest.model_validate(apply)))


def report_examples() -> None:
    """Real reports of the sample site (English and Arabic), rendered by the same code as the live route."""
    from urbanova.service.handlers import report_job
    from urbanova.service.filestore import LocalFileStore
    from urbanova.service.models import ReportRequest

    result = read("analyse.response.sample_site.json")["result"]
    request = read("analyse.request.sample_site.json")["request"]
    for lang in ("en", "ar"):
        req = {"tenant_id": TENANT, "result": result, "request": request, "design_id": "baseline", "lang": lang,
               "project": {"name": "Sample site (SYNTHETIC)", "location_label": "New Cairo, Egypt", "prepared_for": None},
               "output_prefix": f"tenants/{TENANT}/jobs/{JOB_REPORT}/report"}
        write(f"report.request.{lang}.json", req)
        tmp = Path(tempfile.mkdtemp(prefix="urbanova_example_report_"))
        store = Path(tempfile.mkdtemp(prefix="urbanova_example_store_"))
        try:
            write(f"report.response.{lang}.json", report_job(ReportRequest.model_validate(req), req, tmp / "out", LocalFileStore(store)))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)
            shutil.rmtree(store, ignore_errors=True)


def error_and_probe_examples() -> None:
    import io
    import os

    os.environ["URBANOVA_SERVICE_EXAMPLES"] = str(OUT)
    from fastapi.testclient import TestClient

    from urbanova.service.app import create_app

    client = TestClient(create_app(mode="mock", keys=[EXAMPLE_KEY]))
    h = {"X-Request-Id": REQ_ID}
    k = {**h, "X-Service-Key": EXAMPLE_KEY}
    write("health.json", client.get("/internal/health").json())
    write("error.401.json", client.post("/internal/v2/analyse", json=read("analyse.request.sample_site.json"), headers=h).json())
    write("error.422.json", client.post("/internal/v2/analyse", json=read("analyse.request.invalid.json"), headers=k).json())
    big = {**k, "Content-Length": str(11 * 1024 * 1024), "Content-Type": "application/json"}
    write("error.413.json", client.post("/internal/v2/ai/ask", content=b"{}", headers=big).json())
    write("error.415.json", client.post("/internal/v2/extract-rules", files={"file": ("tool.exe", io.BytesIO(b"MZ..."), "application/octet-stream")},
                                        data={"tenant_id": TENANT}, headers=k).json())
    write("error.503.json", error_body("busy", "The engine is running its maximum number of analyses; retry after Retry-After seconds.", [], REQ_ID))
    write("error.504.json", error_body("deadline", "The analysis did not finish within the 14-minute deadline and was stopped.", [], REQ_ID))
    write("ready.json", ready_now())


def ready_now() -> dict:
    """Readiness as the service computes it on this machine (urbanova/service/ready.py)."""
    from urbanova.service.ready import readiness

    return readiness()


def main() -> int:
    offline = "--offline" in sys.argv[1:]
    analyse_examples(offline)
    extract_examples()
    ai_examples()
    report_examples()
    error_and_probe_examples()
    print("done:", OUT)
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except OSError as exc:  # a missing or unreadable input file (samples/, case_studies/)
        raise SystemExit(f"Could not read or write a file: {exc}")
