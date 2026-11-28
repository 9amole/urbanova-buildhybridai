"""The CI helper scripts (S20 Steps 7+8): test shards, secret scan, contract guard, and the workflow's pinning."""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))

import ci_shard  # noqa: E402
import contract_guard  # noqa: E402
import secret_scan  # noqa: E402

WORKFLOW = ROOT / ".github" / "workflows" / "ci.yml"


def test_shards_cover_every_test_file_once():
    all_files = sorted(p.relative_to(ROOT).as_posix() for p in (ROOT / "tests").glob("test_*.py"))
    for n in (1, 2, 3, 5):
        parts = ci_shard.shards(n)
        flat = [f for s in parts for f in s]
        assert len(parts) == n
        assert sorted(flat) == all_files  # each file in exactly one shard
    assert ci_shard.shards(3) == ci_shard.shards(3)  # deterministic


def test_shard_cli_rejects_bad_arguments(capsys):
    assert ci_shard.main(["3", "0"]) == 2
    assert ci_shard.main(["3", "4"]) == 2
    assert ci_shard.main(["x", "1"]) == 2
    assert ci_shard.main(["3", "2"]) == 0
    assert "tests/test_" in capsys.readouterr().out


def test_secret_scan_catches_a_planted_key_without_printing_it(tmp_path, monkeypatch, capsys):
    monkeypatch.setattr(secret_scan, "ROOT", tmp_path)
    fake = "gsk_" + "A1b2C3d4" * 4  # shaped like a Groq key, not a real one
    (tmp_path / "leak.py").write_text(f'KEY = "{fake}"\n', encoding="utf-8")
    (tmp_path / "clean.py").write_text("x = 1\n", encoding="utf-8")
    (tmp_path / ".env").write_text("anything\n", encoding="utf-8")
    (tmp_path / ".env.example").write_text("URBANOVA_SERVICE_KEYS=\n", encoding="utf-8")
    assert secret_scan.main(["leak.py", "clean.py", ".env", ".env.example"]) == 1
    out = capsys.readouterr().out
    assert "leak.py:1: Groq API key" in out
    assert ".env: a file that must never be committed" in out
    assert ".env.example" not in out.replace("4 files", "")
    assert fake not in out


def test_secret_scan_allows_the_known_fake_values(tmp_path, monkeypatch):
    monkeypatch.setattr(secret_scan, "ROOT", tmp_path)
    (tmp_path / "t.py").write_text('k = "sk-TEST' + "x" * 24 + '"\npassword = secrets.token_urlsafe(16)\n', encoding="utf-8")
    assert secret_scan.scan(["t.py"]) == []


def test_secret_scan_passes_the_repository():
    assert secret_scan.scan(secret_scan.tracked_files()) == []


@pytest.mark.parametrize("changed, ok", [
    ([], True),
    (["urbanova/report.py"], True),
    (["schemas/analyse.request.json"], False),
    (["examples/service/report.request.en.json"], False),
    (["schemas/analyse.request.json", "docs/INTEGRATION_CONTRACT.md"], True),
])
def test_contract_guard(changed, ok):
    assert contract_guard.check(changed)[0] is ok


def test_the_workflows_are_the_known_ones():
    # Guards the parametrised check below: an empty or renamed workflows folder must fail, not pass with nothing checked.
    assert {p.name for p in WORKFLOW.parent.glob("*.yml")} == {"ci.yml", "e2e.yml"}


@pytest.mark.parametrize("workflow", sorted(WORKFLOW.parent.glob("*.yml")), ids=lambda p: p.name)
def test_every_workflow_pins_its_actions_by_commit_sha(workflow):
    uses = re.findall(r"uses:\s*(\S+)", workflow.read_text(encoding="utf-8"))
    assert uses, "no actions found"
    for u in uses:
        assert re.fullmatch(r"[\w.-]+/[\w.-]+@[0-9a-f]{40}", u), f"not pinned by SHA: {u}"


def test_e2e_expected_answers_match_the_case_study():
    """The E2E test's expected numbers come from CASE_STUDY.md (the prototype run), not from the service."""
    case = ROOT / "case_studies" / "new_cairo_nc01"
    exp = json.loads((case / "e2e_expected.json").read_text(encoding="utf-8"))
    text = (case / "CASE_STUDY.md").read_text(encoding="utf-8")
    m = exp["design_metrics"]
    for label, metric in [("Green space", "green_space_pct"), ("Hard surface (roads + parking)", "hard_surface_pct")]:
        row = re.search(rf"\| {re.escape(label)} \| ([\d.]+) % \| \**([\d.]+) %", text)
        assert row, label
        assert (float(row[1]), float(row[2])) == (m["baseline"][metric], m["alternative"][metric])
    assert "17 buildings, 7 roads, 2 parking areas, 2 green areas, 1 pool, 10 trees and 42 paved" in text
    by = exp["plan_from_dxf"]["by_type"]
    assert (by["building"], by["road"], by["parking"], by["green_space"], by["water"], by["tree"], by["open_space"]) == (17, 7, 2, 2, 1, 10, 42)
    verified = set(exp["rules_from_pdf"]["to_verify"])
    for design in ("baseline", "alternative"):
        checks = exp["planning_checks"][design]
        assert checks, design  # never an empty expectation
        assert set(checks) <= verified, f"{design}: a check for a rule that is never verified"
        assert set(checks.values()) <= {"passes", "fails"}, design
    assert all(v == "passes" for v in exp["planning_checks"]["alternative"].values())
    assert {r for r, v in exp["planning_checks"]["baseline"].items() if v == "fails"} == {"max_height_m", "max_floors", "min_green_space_pct"}
    for name, (lo, hi) in exp["site_conditions_ranges"].items():
        assert lo < hi, name


def test_workflow_is_valid_yaml_with_the_planned_jobs():
    yaml = pytest.importorskip("yaml")
    wf = yaml.safe_load(WORKFLOW.read_text(encoding="utf-8"))
    jobs = wf["jobs"]
    assert set(jobs) == {"test", "secrets", "contract-guard", "image", "publish"}
    assert wf["permissions"] == {"contents": "read"}
    assert jobs["publish"]["permissions"]["packages"] == "write"
    assert set(jobs["publish"]["needs"]) == {"test", "secrets", "image"}
    assert jobs["test"]["strategy"]["matrix"]["shard"] == [1, 2, 3]
