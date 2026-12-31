"""Derive two deterministic input batches from analytics/results.csv.

  python batches.py <out_dir>   -> writes batch1.csv and batch2.csv
"""

from __future__ import annotations

import csv
import sys
from pathlib import Path

SOURCE = Path(__file__).resolve().parent.parent / "analytics" / "results.csv"
GLUCOSE_LOINC = "2345-7"
LAST_FIRST_BATCH_ORDER = "ORD00300"
FIRST_RESENT_ORDER = "ORD00291"
# observation_id -> (corrected value, flag)
CORRECTIONS = {
    "GEN00001-1-1": ("16.4", "H"),
    "GEN00001-1-2": ("12.5", "H"),
    "GEN00001-1-3": ("120.0", "L"),
}


def _with_specimen(row: dict) -> dict:
    return {**row, "specimen_type": "SER" if row["loinc"] == GLUCOSE_LOINC else "BLD"}


def _bad_rows(row: dict) -> list[dict]:
    """Eight rows made from one good row, each breaking a single rule."""
    def bad(name: str, **changes: str) -> dict:
        return {**row, "observation_id": name, **changes}

    low, high = float(row["ref_low"]), float(row["ref_high"])
    inside = [f"{low + (high - low) * share:.1f}" for share in (0.4, 0.6)]
    return [
        bad("BAD-KEY", patient_id=""),
        bad("BAD-UNIT", care_unit="Basement"),
        bad("BAD-NUMBER", value="twelve"),
        bad("BAD-TIME", collected_at="yesterday"),
        bad("BAD-ORDER", collected_at=row["resulted_at"], resulted_at=row["collected_at"]),
        bad("BAD-FLAG", flag="N" if row["flag"] != "N" else "H"),
        bad("BAD-DUP", value=inside[0], flag="N"),
        bad("BAD-DUP", value=inside[1], flag="N"),
    ]


def _write(path: Path, rows: list[dict]) -> None:
    with path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def write_batches(out_dir) -> tuple[str, str]:
    with SOURCE.open(newline="", encoding="utf-8") as f:
        rows = list(csv.DictReader(f))
    first = [r for r in rows if r["order_id"] <= LAST_FIRST_BATCH_ORDER]
    new = [_with_specimen(r) for r in rows if r["order_id"] > LAST_FIRST_BATCH_ORDER]
    resent = [_with_specimen(r) for r in first if r["order_id"] >= FIRST_RESENT_ORDER]
    corrected = [
        _with_specimen({**r, "value": CORRECTIONS[r["observation_id"]][0],
                        "flag": CORRECTIONS[r["observation_id"]][1], "status": "corrected"})
        for r in first if r["observation_id"] in CORRECTIONS
    ]
    second = new + resent + corrected + [new[0]] + _bad_rows(new[0])

    out = Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)
    paths = out / "batch1.csv", out / "batch2.csv"
    _write(paths[0], first)
    _write(paths[1], second)
    return str(paths[0]), str(paths[1])


if __name__ == "__main__":
    for written in write_batches(sys.argv[1]):
        print(written)
