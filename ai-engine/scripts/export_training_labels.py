"""Export the opt-in correction examples (S17, urbanova/labels.py) as a training table for the shape model.

Same columns as validation/feature_classifier_table.csv.gz (area, split, label, the 13 shape features), plus the layer
name and entity, so `scripts/train_feature_classifier.py` can learn from real CAD drawings once enough exist (split by
`area`, which is one drawing). Contains no coordinates or names.

    python scripts/export_training_labels.py [out.csv.gz]     (uses URBANOVA_DATA_DIR like the app)
"""

from __future__ import annotations

import csv
import gzip
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import labels, shape_model  # noqa: E402


def main() -> None:
    out = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "data" / "training" / "cad_corrections.csv.gz"
    out.parent.mkdir(parents=True, exist_ok=True)
    rows = labels.export_rows()
    cols = ["area", "split", "label"] + shape_model.FEATURES + ["layer", "entity"]
    with gzip.open(out, "wt", encoding="utf-8", newline="") as fh:
        w = csv.DictWriter(fh, fieldnames=cols)
        w.writeheader()
        w.writerows(rows)
    drawings = len({r["area"] for r in rows})
    print(f"Wrote {len(rows)} corrected shapes from {drawings} drawing(s) to {out}")


if __name__ == "__main__":
    main()
