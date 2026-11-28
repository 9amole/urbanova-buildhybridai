"""Evaluate OCR of scanned planning documents (S13). Needs Tesseract with Arabic and English data.

The two planning documents with a text layer (the English/Arabic sample and the New Cairo case study) are turned into
image-only PDFs, as if scanned: every page is rendered by PDFium at SCAN_DPI and saved as an image (no text layer). Both
versions go through the engine's own extract_rules(). The text-layer candidates are the reference; for the scanned copy
the script reports precision and recall of (rule type, value, page), the OCR word confidence and the time per page.

    python scripts/eval_ocr.py            → validation/ocr_eval.json and a Markdown summary on stdout

Limits: a clean digital rendering is easier than a real scan (no skew, stains, stamps or handwriting), so these numbers
are an upper bound for real scans.
"""

from __future__ import annotations

import io
import json
import sys
import time
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import ocr  # noqa: E402
from urbanova.engine import extract_rules  # noqa: E402

SCAN_DPI = 200
DOCS = [("Sample planning conditions (English + Arabic)", ROOT / "samples" / "sample_planning_conditions.pdf"),
        ("New Cairo NC-01 planning conditions", ROOT / "case_studies" / "new_cairo_nc01" / "nc01_planning_conditions.pdf")]


def as_scan(pdf: bytes) -> bytes:
    import pypdfium2 as pdfium

    doc = pdfium.PdfDocument(pdf)
    imgs = [doc[i].render(scale=SCAN_DPI / 72.0, grayscale=True).to_pil() for i in range(len(doc))]
    doc.close()
    buf = io.BytesIO()
    imgs[0].save(buf, "PDF", resolution=float(SCAN_DPI), save_all=True, append_images=imgs[1:])
    return buf.getvalue()


def _key(c: dict) -> tuple:
    v = c.get("value")
    return (c["rule_type"], round(v, 2) if isinstance(v, (int, float)) else (c.get("value_text") or "").strip().lower(), c["page"])


def evaluate(name: str, path: Path) -> dict:
    raw = path.read_bytes()
    ref = extract_rules(path.name, raw)
    t = time.perf_counter()
    got = extract_rules("scan.pdf", as_scan(raw))
    dt = time.perf_counter() - t
    want, have = {_key(c) for c in ref["candidates"]}, {_key(c) for c in got["candidates"]}
    tp = want & have
    return {"document": name, "pages": ref["pages"], "reference_candidates": len(want), "ocr_candidates": len(have), "matched": len(tp),
            "precision": round(len(tp) / len(have), 3) if have else None, "recall": round(len(tp) / len(want), 3) if want else None,
            "missed": sorted(map(str, want - have)), "extra": sorted(map(str, have - want)),
            "mean_word_confidence": [p["mean_word_confidence"] for p in got["pages_read_by_ocr"]],
            "all_ocr_candidates_low_confidence": all(c["confidence"] == "low" and c["source"] == "ocr" for c in got["candidates"]),
            "seconds_per_page": round(dt / max(ref["pages"], 1), 1)}


def main() -> None:
    ok, why = ocr.available()
    if not ok:
        sys.exit(f"OCR is not available: {why}")
    res = {"generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "scan_dpi": SCAN_DPI, "documents": [evaluate(*d) for d in DOCS]}
    out = ROOT / "validation" / "ocr_eval.json"
    out.write_text(json.dumps(res, indent=1, ensure_ascii=False), encoding="utf-8")
    print(f"Wrote {out.relative_to(ROOT)}\n")
    print("| Document | Pages | Rules from the text layer | Found again from the scan | Precision | Recall | OCR word confidence | Seconds per page |")
    print("|---|---|---|---|---|---|---|---|")
    for d in res["documents"]:
        print(f"| {d['document']} | {d['pages']} | {d['reference_candidates']} | {d['matched']} | {d['precision']} | {d['recall']} | "
              f"{', '.join(f'{c:g} %' for c in d['mean_word_confidence'] if c is not None)} | {d['seconds_per_page']} |")


if __name__ == "__main__":
    main()
