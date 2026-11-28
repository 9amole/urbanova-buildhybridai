"""Split the test files into N shards of similar size for parallel CI jobs (deterministic).

    python scripts/ci_shard.py 3 1        -> the test files of shard 1 of 3 (space-separated), for pytest

Files are balanced by size (a rough proxy for run time): largest first, each into the currently smallest shard.
"""

from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def shards(n: int, tests_dir: Path = ROOT / "tests") -> list[list[str]]:
    files = sorted(tests_dir.glob("test_*.py"), key=lambda p: (-p.stat().st_size, p.name))
    out: list[list[str]] = [[] for _ in range(n)]
    sizes = [0] * n
    for f in files:
        i = min(range(n), key=lambda k: (sizes[k], k))
        out[i].append(f.relative_to(ROOT).as_posix())
        sizes[i] += f.stat().st_size
    return [sorted(s) for s in out]


def main(argv: list[str]) -> int:
    if len(argv) != 2 or not all(a.isdigit() for a in argv) or not 1 <= int(argv[1]) <= int(argv[0]):
        print("usage: ci_shard.py <shards> <index 1..shards>", file=sys.stderr)
        return 2
    print(" ".join(shards(int(argv[0]))[int(argv[1]) - 1]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
