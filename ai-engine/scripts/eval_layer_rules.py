"""Evaluate the plan-classification rules (S17): layer names → feature types, and circles → trees.

1. Layer names: every name in scripts/eval_sets/layer_names.json goes through plans.classify({}, layer). Reported:
   correct, unclassified (a person must choose: safe) and wrong (a confident wrong type: the costly error).
2. Circles: the New Cairo case-study DXF with every layer renamed to "0" (as in a drawing with meaningless layers):
   how many of its tree circles become trees, and how many other shapes are wrongly called trees.

    python scripts/eval_layer_rules.py [label]   → validation/layer_rules_eval.json (one entry per label) + summary
"""

from __future__ import annotations

import json
import sys
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import plans  # noqa: E402


def layers() -> dict:
    gold = json.loads((ROOT / "scripts" / "eval_sets" / "layer_names.json").read_text(encoding="utf-8"))["items"]
    rows = [(name, want, plans.classify({}, name)[0]) for name, want in gold]
    out = Counter("correct" if got == want else "unclassified" if got == "unclassified" else "wrong" for _, want, got in rows)
    return {"items": len(rows), **out, "wrong_items": [(n, w, g) for n, w, g in rows if g not in (w, "unclassified")],
            "unclassified_items": [(n, w) for n, w, g in rows if g == "unclassified" and w != "unclassified"]}


def circles() -> dict:
    import ezdxf

    src = ROOT / "case_studies" / "new_cairo_nc01" / "nc01_baseline_plan.dxf"
    doc = ezdxf.readfile(src)
    truth = {}
    for e in doc.modelspace():
        truth[e.dxf.handle] = plans.classify({}, e.dxf.get("layer", "0"))[0]
        e.dxf.layer = "0"
    tmp = ROOT / "data" / "nc01_layers_hidden.dxf"
    tmp.parent.mkdir(exist_ok=True)
    doc.saveas(tmp)
    items, _, _, _ = plans.parse_dxf(str(tmp), "EPSG:32636")
    tmp.unlink()
    got = [(truth.get(ref.split()[-1], "?"), plans.classify(props, layer)[0]) for _, props, ref, layer in items]
    trees = sum(1 for t, _ in got if t == "tree")
    return {"tree_circles": trees, "found_as_tree": sum(1 for t, g in got if t == "tree" and g == "tree"),
            "other_shapes": len(got) - trees, "wrongly_called_tree": sum(1 for t, g in got if t != "tree" and g == "tree")}


def main() -> None:
    label = sys.argv[1] if len(sys.argv) > 1 else "current"
    out = ROOT / "validation" / "layer_rules_eval.json"
    data = json.loads(out.read_text(encoding="utf-8")) if out.exists() else {}
    data[label] = {"generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"), "layers": layers(), "circles": circles()}
    out.write_text(json.dumps(data, indent=1, ensure_ascii=False), encoding="utf-8")
    for k, v in data.items():
        if "layers" not in v:  # the held-out list is scored separately (once, see AI_EVALUATION.md)
            print(f"{k:<8} {v.get('correct', 0)}/{v['items']} correct, {v.get('unclassified', 0)} unclassified, {v.get('wrong', 0)} wrong")
            continue
        L, C = v["layers"], v["circles"]
        print(f"{k:<8} layers: {L.get('correct', 0)}/{L['items']} correct, {L.get('unclassified', 0)} unclassified, {L.get('wrong', 0)} wrong | "
              f"circles: {C['found_as_tree']}/{C['tree_circles']} trees found, {C['wrongly_called_tree']} of {C['other_shapes']} others called trees")


if __name__ == "__main__":
    main()
