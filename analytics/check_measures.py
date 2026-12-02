"""Compute the report's measures from results.csv in plain Python, so the
Power BI visuals can be checked against an independent calculation.

  python analytics/check_measures.py   -> prints and writes analytics/expected.md
"""

from __future__ import annotations

import csv
import statistics
from collections import defaultdict
from datetime import datetime
from pathlib import Path

HERE = Path(__file__).resolve().parent
TARGET = {"Emergency": 60, "Inpatient": 180}


def pct_inc(values: list[float], p: float) -> float:
    """Excel/DAX PERCENTILE.INC."""
    v = sorted(values)
    k = (len(v) - 1) * p
    lo = int(k)
    return v[lo] + (v[min(lo + 1, len(v) - 1)] - v[lo]) * (k - lo)


def measures(rows: list[dict]) -> dict[str, str]:
    orders: dict[str, tuple[float, int]] = {}
    for r in rows:
        tat = int((datetime.fromisoformat(r["resulted_at"]) - datetime.fromisoformat(r["collected_at"])).total_seconds() // 60)
        orders[r["order_id"]] = (tat, TARGET.get(r["care_unit"], 240))
    tats = [t for t, _ in orders.values()]
    abnormal = sum(r["flag"] != "N" for r in rows)
    return {
        "Results": str(len(rows)),
        "Orders": str(len(orders)),
        "Patients": str(len({r["patient_id"] for r in rows})),
        "Abnormal Results": str(abnormal),
        "Abnormal Rate": f"{abnormal / len(rows):.1%}",
        "Median TAT (min)": f"{statistics.median(tats):g}",
        "P90 TAT (min)": f"{pct_inc(tats, 0.9):.1f}",
        "Within Target %": f"{sum(t <= g for t, g in orders.values()) / len(orders):.1%}",
    }


def main() -> None:
    rows = list(csv.DictReader((HERE / "results.csv").open(encoding="utf-8")))
    lines = ["# Expected values for the report", "",
             "Computed by `check_measures.py` from `results.csv`; each Power BI card and table should match.", "",
             "| Slice | " + " | ".join(measures(rows)) + " |", "|---" * (len(measures(rows)) + 1) + "|"]
    slices = [("All", rows)]
    by_unit = defaultdict(list)
    for r in rows:
        by_unit[r["care_unit"]].append(r)
    slices += sorted(by_unit.items())
    for name, subset in slices:
        lines.append(f"| {name} | " + " | ".join(measures(subset).values()) + " |")
    by_test = defaultdict(list)
    for r in rows:
        by_test[r["test"]].append(r)
    lines += ["", "| Test | Results | Abnormal Rate |", "|---|---|---|"]
    for test, subset in sorted(by_test.items()):
        m = measures(subset)
        lines.append(f"| {test} | {m['Results']} | {m['Abnormal Rate']} |")
    text = "\n".join(lines) + "\n"
    (HERE / "expected.md").write_text(text, encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
