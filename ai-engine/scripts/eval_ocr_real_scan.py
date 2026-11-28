"""S19: OCR on a real scanned Egyptian planning document (first test on a real scan, not a rendering).

The document is the executive regulations of the Unified Building Law 119/2008 (Ministerial Decree 144/2009), a 162-page
scan with no text layer, published by manshurat.org. The PDF itself is not kept in the repository; pass its path:

    python scripts/eval_ocr_real_scan.py <path to the PDF>

It goes through the engine's own extract_rules() (Tesseract ara+eng on every page). The script records OCR word
confidence per page, time, and every rule candidate with its page and the words it was read from, then writes
validation/ocr_real_scan.json. Whether each candidate is right is then checked by hand against the page image
(see the "manual_check" block, filled in from that review).

The regulations are national rules written as prose ("the height shall not exceed one and a half times the street width"),
not a permit letter for one plot, so most of their numbers are not plot conditions. Candidates are expected to be few and
noisy; the point is how OCR copes with a real Arabic scan.
"""

from __future__ import annotations

import hashlib
import json
import statistics
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import ocr  # noqa: E402
from urbanova.engine import extract_rules  # noqa: E402

SOURCE = {"title": "اللائحة التنفيذية لقانون البناء رقم 119 لسنة 2008 (قرار وزير الإسكان 144 لسنة 2009)",
          "page": "https://manshurat.org/node/12555", "publisher": "منشورات قانونية (manshurat.org)"}


def main() -> int:
    if len(sys.argv) < 2:
        raise SystemExit("Usage: python scripts/eval_ocr_real_scan.py <path to the PDF>")
    path = Path(sys.argv[1])
    try:
        raw = path.read_bytes()
    except OSError as exc:
        raise SystemExit(f"Could not read the PDF {path}: {exc}")
    t = time.perf_counter()
    out = extract_rules(path.name, raw)
    secs = time.perf_counter() - t
    ocr_pages = out.get("pages_read_by_ocr") or []
    confs = [p["mean_word_confidence"] for p in ocr_pages if p.get("mean_word_confidence") is not None]
    cands = [{k: c.get(k) for k in ("rule_type", "value", "unit", "value_text", "page", "confidence", "exact_text")} for c in out["candidates"]]
    res = {"source": {**SOURCE, "sha256": hashlib.sha256(raw).hexdigest(), "bytes": len(raw)},
           "ocr_available": ocr.available()[0], "tesseract": "5.4.0 (UB-Mannheim build), ara + eng (tessdata_fast 4.1.0)",
           "pages": out.get("pages"), "pages_read_by_ocr": len(ocr_pages),
           "confidence_by_page": {p["page"]: p.get("mean_word_confidence") for p in ocr_pages},
           "ocr_word_confidence": {"median": round(statistics.median(confs), 1) if confs else None, "min": min(confs) if confs else None,
                                   "max": max(confs) if confs else None, "pages_below_70": sum(c < 70 for c in confs)},
           "seconds": round(secs), "seconds_per_page": round(secs / max(1, out.get("pages") or 1), 2),
           "candidates": cands, "conflicts": out.get("conflicts"),"issues_count": len(out.get("issues") or [])}
    dest = ROOT / "validation" / "ocr_real_scan.json"
    if dest.exists():  # keep a manual review already recorded
        try:
            old = json.loads(dest.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            old = {}  # an unreadable earlier file only means no manual review to keep
        if old.get("manual_check") and old.get("source", {}).get("sha256") == res["source"]["sha256"]:
            res["manual_check"] = old["manual_check"]
    dest.write_text(json.dumps(res, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in res.items() if k not in ("candidates", "confidence_by_page")}, ensure_ascii=False, indent=1))
    for c in cands:
        print(c["page"], c["rule_type"], c["value"], c["unit"], "|", (c.get("exact_text") or "")[:90])
    return 0


if __name__ == "__main__":
    sys.exit(main())
