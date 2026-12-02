import csv
import os
from pathlib import Path

import pytest

from xray import data

ROOT = os.environ.get("KERMANY_DIR")
SPLIT = Path(__file__).resolve().parent.parent / "split.csv"

pytestmark = pytest.mark.skipif(not ROOT, reason="KERMANY_DIR is not set")


def count(records, splits, label):
    return sum(1 for r in records if r.split in splits and r.label == label)


def test_real_split_matches_committed():
    records = data.carve_val(data.scan(ROOT))
    with open(SPLIT, newline="") as f:
        rows = list(csv.DictReader(f))
    mine = [(r.path, r.label, r.kind, r.patient, r.split) for r in sorted(records, key=lambda r: r.path)]
    committed = [(r["path"], int(r["label"]), r["kind"], int(r["patient"]), r["split"]) for r in rows]
    assert mine == committed
    assert (count(records, ("train", "val"), 0), count(records, ("train", "val"), 1)) == (1349, 3883)
    assert (count(records, ("test",), 0), count(records, ("test",), 1)) == (234, 390)
    seen = {}
    for r in records:
        seen.setdefault(r.patient, set()).add(r.split)
    assert all(len(s) == 1 for s in seen.values())
