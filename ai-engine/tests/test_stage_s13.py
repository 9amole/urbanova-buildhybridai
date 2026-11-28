"""Stage S13: scanned planning documents read by Tesseract OCR. Offline; the real-OCR test runs only when Tesseract
with Arabic and English data is installed."""

import io

import pytest
from PIL import Image, ImageDraw, ImageFont

from conftest import make_project, upload


def scanned_pdf(lines: list[str]) -> bytes:
    """An image-only PDF (no text layer), like a scan: the lines are drawn as pixels."""
    img = Image.new("L", (1700, 2200), 255)
    d = ImageDraw.Draw(img)
    try:
        font = ImageFont.truetype("arial.ttf", 44)
    except OSError:
        font = ImageFont.load_default(size=44)
    for i, line in enumerate(lines):
        d.text((120, 200 + i * 90), line, fill=0, font=font)
    buf = io.BytesIO()
    img.save(buf, "PDF", resolution=200.0)
    return buf.getvalue()


SCAN = ["PLANNING CONDITIONS - PLOT 7", "The maximum building height is 18 m.", "The minimum setback is 4 m from every plot boundary."]


def _fake_ocr(monkeypatch, text="\n".join(SCAN), conf=91.5):
    from urbanova import ocr

    calls = []
    monkeypatch.setattr(ocr, "available", lambda: (True, ""))
    monkeypatch.setattr(ocr, "read_pdf_page", lambda path, i: (calls.append(i), (text, conf))[1])
    return calls


def test_without_tesseract_a_scan_is_reported_unread_not_guessed(monkeypatch):
    from urbanova import ocr
    from urbanova.engine import extract_rules

    monkeypatch.setattr(ocr, "available", lambda: (False, "Tesseract OCR is not installed on this server."))
    res = extract_rules("scan.pdf", scanned_pdf(SCAN))
    assert res["candidates"] == [] and res["pages_read_by_ocr"] == [] and res["ocr_available"] is False
    assert "no readable text layer" in res["issues"][0] and "not installed" in res["issues"][0]


def test_ocr_text_gives_low_confidence_candidates_that_point_to_the_page(monkeypatch):
    from urbanova.engine import extract_rules

    _fake_ocr(monkeypatch)
    res = extract_rules("scan.pdf", scanned_pdf(SCAN))
    assert res["pages_read_by_ocr"] == [{"page": 1, "mean_word_confidence": 91.5}] and res["pages_with_text"] == 0
    by = {c["rule_type"]: c for c in res["candidates"]}
    assert by["max_height_m"]["value"] == 18 and by["min_setback_m"]["value"] == 4
    for c in res["candidates"]:
        assert c["source"] == "ocr" and c["confidence"] == "low"
        assert any("Read by OCR" in n and "page 1" in n for n in c["notes"])
    assert any("read by OCR" in i for i in res["issues"])


def test_text_pages_are_not_sent_to_ocr(monkeypatch):
    from conftest import SAMPLES
    from urbanova.engine import extract_rules

    calls = _fake_ocr(monkeypatch)
    res = extract_rules("conditions.pdf", (SAMPLES / "sample_planning_conditions.pdf").read_bytes())
    assert calls == [] and res["pages_read_by_ocr"] == [] and all(c["source"] == "text" for c in res["candidates"])


def test_a_scan_is_read_once_per_file(monkeypatch, tmp_path):
    from urbanova import documents

    calls = _fake_ocr(monkeypatch)
    p = tmp_path / "scan.pdf"
    p.write_bytes(scanned_pdf(SCAN))
    a = documents.extract_pages(str(p))
    b = documents.extract_pages(str(p))
    assert a == b and calls == [0]


def test_uploaded_scan_creates_ocr_candidates_for_review(client, auth, monkeypatch):
    _fake_ocr(monkeypatch)
    pid = make_project(client, auth)
    r = upload(client, auth, pid, "scan.pdf", "planning_document", content=scanned_pdf(SCAN))
    assert r.status_code in (200, 201), r.text
    rules = client.get(f"/api/v1/projects/{pid}/rules", headers=auth).json()
    rules = rules.get("rules", rules) if isinstance(rules, dict) else rules
    ocr_rules = [x for x in rules if x["origin"] == "extracted_ocr_pattern_match"]
    assert ocr_rules and all(x["status"] == "candidate" and x["confidence"] == "low" and "Read by OCR" in (x["notes"] or "") for x in ocr_rules)


def _real_ocr():
    from urbanova import ocr

    ocr.available.cache_clear()
    return ocr.available()[0]


@pytest.mark.skipif(not _real_ocr(), reason="Tesseract OCR with Arabic and English data is not installed")
def test_real_tesseract_reads_an_english_scan():
    from urbanova.engine import extract_rules

    res = extract_rules("scan.pdf", scanned_pdf(SCAN))
    by = {c["rule_type"]: c for c in res["candidates"]}
    assert res["pages_read_by_ocr"] and by["max_height_m"]["value"] == 18 and by["min_setback_m"]["value"] == 4
    assert res["pages_read_by_ocr"][0]["mean_word_confidence"] > 60
