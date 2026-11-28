"""Stage S16: the Arabic report (Arabic front part, English appendices). Offline."""

import re

import pytest

from test_stage_s4 import _project_with_run


@pytest.fixture()
def two_reports(client, auth, monkeypatch):
    pid, b = _project_with_run(client, auth, monkeypatch, ai=False)
    rid = b["run"]["id"]
    out = {}
    for lang in ("en", "ar"):
        r = client.post(f"/api/v1/analysis-runs/{rid}/reports", headers=auth, json={"lang": lang})
        assert r.status_code == 201, r.text
        rep = r.json()
        html = client.get(f"/api/v1/reports/{rep['id']}/download?format=html", headers=auth).content.decode("utf-8")
        pdf = client.get(f"/api/v1/reports/{rep['id']}/download?format=pdf", headers=auth).content
        out[lang] = (rep, html, pdf)
    return out


def _arabic_part(html: str) -> str:
    m = re.search(r"<div dir='rtl' lang='ar' class='ar'>(.*?)</div>", html, re.S)
    assert m, "no right-to-left Arabic part"
    return re.sub(r"<[^>]+>", " ", m.group(1))


def test_arabic_report_has_an_rtl_arabic_front_and_english_appendices(two_reports):
    from urbanova import report
    from urbanova.report_ar import T

    rep, html, pdf = two_reports["ar"]
    assert rep["summary"]["language"] == "ar" and "<html lang='ar'>" in html and "@font-face{font-family:'Noto Naskh Arabic'" in html
    ar = _arabic_part(html)
    for title in T()["sections"].values():
        assert title in ar
    assert report.APPX[0] in html and report.APPX[-1] in html  # the technical record stays in English
    assert pdf[:5] == b"%PDF-" and b"NotoNaskh" in pdf  # the Arabic font is embedded in the PDF


def test_every_number_in_the_arabic_part_is_in_the_english_report(two_reports):
    """No number is translated or recomputed: the Arabic sentences only re-use stored values."""
    ar = _arabic_part(two_reports["ar"][1])
    en = re.sub(r"<[^>]+>", " ", two_reports["en"][1])
    nums = set(re.findall(r"[0-9][0-9,]*(?:\.[0-9]+)?", ar)) - {"1", "2", "3", "4", "5"}  # measured values use Western digits; small ones are hotspot numbers
    assert nums, "the Arabic part should contain measured numbers"
    missing = [n for n in nums if n not in en]
    assert not missing, f"numbers in the Arabic part but not in the English report: {missing}"


def test_english_report_is_unchanged_and_language_is_checked(two_reports, client, auth):
    rep, html, _ = two_reports["en"]
    assert rep["summary"]["language"] == "en" and "dir='rtl'" not in html and "Noto Naskh" not in html
    r = client.post(f"/api/v1/analysis-runs/{rep['run_id']}/reports", headers=auth, json={"lang": "fr"})
    assert r.status_code == 422 and "lang" in r.json()["detail"]


def test_the_arabic_catalogue_covers_every_code_the_report_can_show():
    from urbanova.analysis.hotspots import TYPE_LABELS
    from urbanova.interventions import catalogue
    from urbanova.report_ar import T

    t = T()
    assert set(TYPE_LABELS) <= set(t["types"]) and set(catalogue()) <= set(t["interventions"])
    assert {"LARGE_PAVED_AREA", "NO_AFTERNOON_SHADE", "NO_TREES_NEARBY", "EXPOSED_WEST_EDGE", "ORIENTATION_EXPOSES_STREETS", "EXCEEDS_RULE"} <= set(t["causes"])
    assert t["review_status"] == "needs_native_review"


def test_pdf_arabic_is_shaped_for_reportlab():
    from urbanova.report import _shape_ar

    s = _shape_ar("تقرير")
    assert s != "تقرير" and all("ﹰ" <= ch <= "﻿" for ch in s)  # joined presentation forms, reordered
    assert _shape_ar("Hotspot 2") == "Hotspot 2"
