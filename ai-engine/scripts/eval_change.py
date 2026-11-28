"""Evaluate the S15 plain-language parser on the gold set (scripts/eval_sets/change_requests.json).

Each sentence goes through urbanova.ai.change.parse with the configured free model pool (URBANOVA_LLM_* environment).
Pass = the checked request equals the expected one (action, target, amount; depth 15 m when not said), or, for a
"refuse" item, no request comes out. Free-tier failures ("every AI model failed") are counted separately and can be
re-run later: answers are cached, so the script resumes where it stopped.

    python scripts/eval_change.py      → validation/change_eval.json and a Markdown summary on stdout
"""

from __future__ import annotations

import json
import sys
import time
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova.ai import change, llm  # noqa: E402


def same(got: dict, want: dict) -> bool:
    gt, wt = got["target"], want["target"]
    if got["action"] != want["action"] or abs(got["amount"] - want["amount"]) > 1e-6 or set(gt) != set(wt):
        return False
    return all(abs(float(gt[k]) - float(wt[k])) < 1e-6 if isinstance(wt[k], (int, float)) and not isinstance(wt[k], bool) else gt[k] == wt[k] for k in wt)


def main() -> None:
    gold = json.loads((ROOT / "scripts" / "eval_sets" / "change_requests.json").read_text(encoding="utf-8"))
    rows = []
    for it in gold["items"]:
        t0 = time.perf_counter()
        try:
            r = change.parse(it["text"], gold["hotspots"])
            got, why, model = r["request"], None, r["model"]
        except change.ChangeParseError as exc:
            got, why, model = None, str(exc), None
        provider_failure = got is None and ("Every AI model failed" in (why or "") or "No AI model is available" in (why or ""))
        ok = None if provider_failure else (got is None if it["expect"] == "refuse" else got is not None and same(got, it["expect"]))
        rows.append({"id": it["id"], "lang": it["lang"], "text": it["text"], "expect": it["expect"], "got": got, "why": why, "model": model,
                     "outcome": "provider_failure" if provider_failure else "pass" if ok else "fail", "seconds": round(time.perf_counter() - t0, 1)})
        print(f"{it['id']:>2} {rows[-1]['outcome']:<16} {it['text'][:60]}")
    res = {"generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "providers": [f"{p['name']}:{p['model']}" for p in llm.configured()], "rows": rows}
    (ROOT / "validation" / "change_eval.json").write_text(json.dumps(res, indent=1, ensure_ascii=False), encoding="utf-8")
    print("\n| Group | Items | Pass | Fail | Provider failure (free-tier cap) |\n|---|---|---|---|---|")
    for name, sel in (("English, should parse", lambda r: r["lang"] == "en" and r["expect"] != "refuse"), ("Arabic, should parse", lambda r: r["lang"] == "ar" and r["expect"] != "refuse"),
                      ("Should refuse", lambda r: r["expect"] == "refuse")):
        c = Counter(r["outcome"] for r in rows if sel(r))
        print(f"| {name} | {sum(c.values())} | {c['pass']} | {c['fail']} | {c['provider_failure']} |")


if __name__ == "__main__":
    main()
