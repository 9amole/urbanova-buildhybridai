"""Contract guard for CI: a change to the machine-readable contract must come with a change to its document.

    python scripts/contract_guard.py <base ref>      e.g. origin/main

If anything under schemas/ or examples/service/ changed against the base, docs/INTEGRATION_CONTRACT.md must have
changed too, so the backend team always sees contract changes. Exit code 1 otherwise.
"""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CONTRACT_PATHS = ("schemas/", "examples/service/")
CONTRACT_DOC = "docs/INTEGRATION_CONTRACT.md"


def check(changed: list[str]) -> tuple[bool, str]:
    contract = [p for p in changed if p.startswith(CONTRACT_PATHS)]
    if not contract:
        return True, "no contract files changed"
    if CONTRACT_DOC in changed:
        return True, f"{len(contract)} contract file(s) changed together with {CONTRACT_DOC}"
    return False, (f"{len(contract)} contract file(s) changed ({', '.join(contract[:5])}{' …' if len(contract) > 5 else ''}) "
                   f"but {CONTRACT_DOC} did not: describe the change for the backend team.")


def changed_files(base: str) -> list[str]:
    out = subprocess.run(["git", "diff", "--name-only", f"{base}...HEAD"], cwd=ROOT, capture_output=True, text=True, check=True).stdout
    return [line for line in out.splitlines() if line]


def main(argv: list[str]) -> int:
    if len(argv) != 1:
        print("usage: contract_guard.py <base ref>", file=sys.stderr)
        return 2
    ok, why = check(changed_files(argv[0]))
    print(("contract guard: " if ok else "contract guard FAILED: ") + why)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
