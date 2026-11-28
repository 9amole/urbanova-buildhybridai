"""The AI evidence pack fits free-tier request limits on a realistic project (found by the NC-01 end-to-end test).

On NC-01 (59 and 100 hotspots) the pack was 32.6k characters and every free Groq model refused it with HTTP 413. The
pack now leaves out the lowest-priority short hotspot entries until it fits evidence.PACK_BUDGET_CHARS, and sums them up.
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from urbanova.ai import bundle_from_result, evidence, fallback
from urbanova.ai.validate import validate

EX = Path(__file__).resolve().parents[1] / "examples" / "service"


def _result(name: str) -> dict:
    return json.loads((EX / name).read_text(encoding="utf-8"))["result"]


@pytest.fixture(scope="module")
def nc01():
    return _result("analyse.response.nc01.json")


@pytest.mark.parametrize("design_id", ["baseline", "alternative"])
def test_a_realistic_project_fits_the_budget_and_sums_up_the_rest(nc01, design_id):
    bundle = bundle_from_result(nc01, design_id)
    total = len(bundle["hotspots"])
    pack = evidence.build(bundle)
    listed = pack["hotspots"]
    assert len(evidence.canonical(pack)) <= evidence.PACK_BUDGET_CHARS
    assert evidence.DETAILED_HOTSPOTS <= len(listed) < total
    assert pack["site"]["hotspot_count"] == total  # the true count is still stated
    rest = pack["site"]["hotspots_not_listed"]
    assert rest["count"] + len(listed) == total
    by_number = sorted(bundle["hotspots"], key=lambda h: h["number"])
    left = by_number[len(listed):]
    assert rest["total_area_m2"] == pytest.approx(sum(h["area_m2"] for h in left), abs=0.1)
    assert [h["number"] for h in listed] == [h["number"] for h in by_number[:len(listed)]]  # the highest priorities stay
    assert pack["order"] == [h["id"] for h in listed]
    assert all("values" in h for h in listed[:evidence.DETAILED_HOTSPOTS])  # the detailed ones are never dropped


def test_a_small_project_is_unchanged():
    res = _result("analyse.response.sample_site.json")
    pack = evidence.build(bundle_from_result(res, "baseline"))
    assert "hotspots_not_listed" not in pack["site"]
    assert len(pack["hotspots"]) == pack["site"]["hotspot_count"]


def test_the_trimmed_pack_still_validates_the_automatic_text(nc01):
    pack = evidence.build(bundle_from_result(nc01, "baseline"))
    _, errs = validate(fallback.build(pack), pack)
    assert errs == []


def test_text_about_a_hotspot_left_out_is_refused(nc01):
    """The AI cannot describe a hotspot it was not given: naming one is an error, so nothing is invented about it."""
    pack = evidence.build(bundle_from_result(nc01, "baseline"))
    blocks = fallback.build(pack)
    missing = pack["site"]["hotspot_count"]  # the lowest-priority hotspot number, never listed on NC-01
    blocks["top_issues"][0]["text"] = f"Hotspot {missing} is the worst place on the site."
    _, errs = validate(blocks, pack)
    assert any(f"no hotspot {missing}" in e for e in errs)


def test_the_left_out_hotspots_can_be_mentioned_through_the_site_block(nc01):
    pack = evidence.build(bundle_from_result(nc01, "baseline"))
    rest = pack["site"]["hotspots_not_listed"]
    blocks = fallback.build(pack)
    blocks["site_status"].append({"text": f"A further {rest['count']} lower-priority hotspots cover {rest['total_area_m2']:g} m² in total.",
                                  "claim_type": "metric_value", "evidence_ids": ["site"]})
    _, errs = validate(blocks, pack)
    assert errs == []
