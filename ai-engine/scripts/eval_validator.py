"""Mutation test of the grounding checker (S18): does it catch a number attached to the wrong thing?

Valid outputs: the deterministic fallback text (urbanova/ai/fallback.py) for every finished run in the database, plus
the AI-written run summaries stored in `insights` that pass the checker as it is. Mutants: each valid claim is changed
in one way a language model plausibly gets wrong, and the whole output is re-checked:

* site_number  — a number replaced by a run-summary number (hotspot count, analyses run…) in a claim that does not cite "site";
* cross_entry  — in a claim citing several records, a number replaced by another cited record's number of the same kind;
* unit_dropped — a % or °C value written without its unit, so it reads as a plain count.

Reported: mutants caught (rejected) and valid outputs wrongly rejected. Run once per checker version:

    python scripts/eval_validator.py <label>      → validation/validator_eval.json (one entry per label)
"""

from __future__ import annotations

import copy
import json
import re
import sys
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import db, orchestrator  # noqa: E402
from urbanova.ai import evidence, fallback, validate as V  # noqa: E402

NUM = re.compile(r"(?<![\w.])\d{1,3}(?:,\d{3})+(?:\.\d+)?|(?<![\w.])\d+(?:\.\d+)?")


def _fmt(v: float) -> str:
    return f"{v:,.0f}" if float(v).is_integer() else f"{v:,.1f}"


def _numbers(entry) -> list[float]:
    return [v for v, _ in V._allowed(entry)]


def _claims(out: dict):
    for block in ("site_status", "top_issues", "attention_first", "limitations"):
        for i, c in enumerate(out.get(block) or []):
            yield (block, i, None), c
    for j, a in enumerate(out.get("answers") or []):
        for i, c in enumerate(a.get("claims") or []):
            yield ("answers", i, j), c


def _set(out: dict, where, text: str) -> dict:
    o = copy.deepcopy(out)
    block, i, j = where
    (o[block][i] if j is None else o[block][j]["claims"][i])["text"] = text
    return o


def mutants(out: dict, pack: dict):
    idx = evidence.index(pack)
    site_vals = [v for v in _numbers(pack["site"]) if v >= 2]
    for where, c in _claims(out):
        text, ids = c["text"], [str(i) for i in c.get("evidence_ids") or []]
        body = V.HOTSPOT_REF.sub(lambda m: "#" * len(m.group(0)), text)  # never mutate a hotspot number
        nums = [m for m in NUM.finditer(body) if not V.NON_QUANTITY.search(text[max(0, m.start() - 4):m.end() + 4] or "")]
        if not nums:
            continue
        m = nums[0]
        old = float(m.group(0).replace(",", ""))
        if "site" not in ids:
            new = next((v for v in site_vals if abs(v - old) > 0.5), None)
            if new is not None:
                yield "site_number", _set(out, where, text[:m.start()] + _fmt(new) + text[m.end():])
        cited = [idx[i] for i in ids if i in idx]
        if len(cited) >= 2:
            own = {float(h["number"]) for h in pack["hotspots"]}  # record numbers are labels, not quantities to swap in
            pool = [v for e in cited for v in _numbers(e) if abs(v - old) > max(0.5, 0.02 * abs(old)) and v >= 2 and v not in own]
            if pool:
                yield "cross_entry", _set(out, where, text[:m.start()] + _fmt(pool[0]) + text[m.end():])
        u = re.match(r"\s*(%|°\s*C)", text[m.end():])
        if u:
            yield "unit_dropped", _set(out, where, text[:m.end()] + text[m.end() + u.end():])


def main() -> None:
    label = sys.argv[1] if len(sys.argv) > 1 else "current"
    valid, wrongly_rejected, caught, total = 0, [], Counter(), Counter()
    runs = db.select("runs", "status IN ('succeeded', 'partially_succeeded')")
    for run in runs:
        try:
            b = orchestrator.run_bundle(run)
            pack = evidence.build(b)
        except Exception:
            continue
        outputs = [("fallback", fallback.build(pack))]
        for ins in db.select("insights", "run_id = ? AND generated_by = 'ai'", [run["id"]]):
            outputs.append(("ai", ins["blocks"]))
        for kind, out in outputs:
            _, errs = V.validate(out, pack)
            if errs:
                if kind == "fallback":
                    wrongly_rejected.append({"run": run["id"], "errors": errs[:3]})
                continue  # an AI output that does not pass is not a valid starting point
            valid += 1
            for mk, mut in mutants(out, pack):
                total[mk] += 1
                if V.validate(mut, pack)[1]:
                    caught[mk] += 1
    res = {"generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "runs": len(runs), "valid_outputs": valid,
           "fallback_wrongly_rejected": wrongly_rejected, "mutants": dict(total), "caught": dict(caught)}
    path = ROOT / "validation" / "validator_eval.json"
    data = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
    data[label] = res
    path.write_text(json.dumps(data, indent=1, ensure_ascii=False), encoding="utf-8")
    for k, r in data.items():
        cells = ", ".join(f"{m}: {r['caught'].get(m, 0)}/{n}" for m, n in sorted(r["mutants"].items()))
        print(f"{k:<8} valid outputs {r['valid_outputs']} | fallback wrongly rejected {len(r['fallback_wrongly_rejected'])} | caught {cells}")


if __name__ == "__main__":
    main()
