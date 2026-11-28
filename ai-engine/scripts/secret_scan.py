"""Scan files for secrets: the same patterns checked before every push, now also in CI.

    python scripts/secret_scan.py                 -> every file tracked by git
    python scripts/secret_scan.py a.py b.json     -> only these files

Exit code 1 when anything is found; the match itself is never printed, only the file, line and kind.
"""

from __future__ import annotations

import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PATTERNS = {
    "Groq API key": r"gsk_[A-Za-z0-9]{20,}",
    "OpenAI-style key": r"sk-(?:proj-)?[A-Za-z0-9_-]{20,}",
    "AWS access key id": r"AKIA[0-9A-Z]{16}",
    "private key block": r"-----BEGIN [A-Z ]*PRIVATE KEY-----",
    "GitHub token": r"gh[pousr]_[A-Za-z0-9]{30,}",
    "Slack token": r"xox[baprs]-[A-Za-z0-9-]{10,}",
    "signed URL signature": r"[?&]sig=[A-Za-z0-9%/+=]{20,}",
    "assigned secret": r"(?i)(password|secret|api_key|apikey|access_token)\s*[=:]\s*[\"'][^\"'\s]{12,}[\"']",
}
FORBIDDEN_NAMES = re.compile(r"(^|/)(\.env(?!\.example$)(\..*)?|fit_token\.txt|demo_credentials\.txt|.*\.sqlite3?)$")  # .env.example is the template
# Fake values used on purpose in tests and examples (never real keys).
ALLOWED = re.compile(r"test-key-not-real|example-service-key-not-a-secret|aws_secret_access_key=\"test\"|\"sk-TEST|secrets\.token_urlsafe\(")
SKIP_SUFFIXES = {".png", ".jpg", ".jpeg", ".pdf", ".tif", ".tiff", ".joblib", ".ttf", ".dxf", ".docx", ".gz", ".zip"}
COMPILED = {k: re.compile(v) for k, v in PATTERNS.items()}


def tracked_files() -> list[str]:
    out = subprocess.run(["git", "ls-files"], cwd=ROOT, capture_output=True, text=True, check=True).stdout
    return [line for line in out.splitlines() if line]


def scan(paths: list[str]) -> list[str]:
    """Findings as 'path:line: kind' (never the secret itself)."""
    found = []
    for rel in paths:
        if FORBIDDEN_NAMES.search(rel.replace("\\", "/")):
            found.append(f"{rel}: a file that must never be committed")
            continue
        p = ROOT / rel
        if p.suffix.lower() in SKIP_SUFFIXES or not p.is_file():
            continue
        try:
            text = p.read_text(encoding="utf-8")
        except (UnicodeDecodeError, OSError):
            continue  # binary or unreadable: not a text secret
        for n, line in enumerate(text.splitlines(), start=1):
            if ALLOWED.search(line):
                continue
            for kind, rx in COMPILED.items():
                if rx.search(line):
                    found.append(f"{rel}:{n}: {kind}")
    return found


def main(argv: list[str]) -> int:
    paths = argv or tracked_files()
    found = scan(paths)
    for f in found:
        print(f)
    print(f"secret scan: {len(paths)} files, {len(found)} finding(s)")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
