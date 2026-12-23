"""Orders from analytics/results.csv, one row per order, with the miss label."""

from __future__ import annotations

from datetime import datetime
from pathlib import Path, PurePath

import numpy as np
import pandas as pd

TARGETS = {"Emergency": 60, "Inpatient": 180, "Outpatient": 240}
FEATURES = ["care_unit", "panel", "hour", "weekend"]
CBC_LOINCS = {"718-7", "6690-2", "777-3"}
CARE_UNITS = ["Emergency", "Inpatient", "Outpatient"]
PANELS = ["CBC", "Glucose"]
COLUMNS = [f"care_unit_{u}" for u in CARE_UNITS] + [f"panel_{p}" for p in PANELS] + ["hour", "weekend"]


def _default_csv(source: PurePath) -> Path:
    """analytics/results.csv at the repo root; a layout too shallow to have one (the image: /app/turnaround) falls back to the relative path, which only training reads."""
    parents = source.parents
    root = parents[3] if len(parents) > 3 else Path()
    return root / "analytics" / "results.csv"


DEFAULT_CSV = _default_csv(Path(__file__).resolve())


def time_features(collected_at: datetime) -> tuple[int, int]:
    """Hour and weekend flag in the offset the timestamp carries (no UTC conversion)."""
    return collected_at.hour, int(collected_at.weekday() >= 5)


def design(frame: pd.DataFrame) -> pd.DataFrame:
    """One-hot care_unit and panel, plus hour and weekend, in the fixed COLUMNS order."""
    out = pd.DataFrame(index=frame.index)
    for u in CARE_UNITS:
        out[f"care_unit_{u}"] = (frame["care_unit"] == u).astype(float)
    for p in PANELS:
        out[f"panel_{p}"] = (frame["panel"] == p).astype(float)
    out["hour"] = frame["hour"].astype(float)
    out["weekend"] = frame["weekend"].astype(float)
    return out[COLUMNS]


def as_array(frame: pd.DataFrame) -> np.ndarray:
    return design(frame).to_numpy(dtype=float)


def load_orders(path: str | Path = DEFAULT_CSV) -> pd.DataFrame:
    raw = pd.read_csv(path, dtype=str)
    rows = []
    for order_id, grp in raw.groupby("order_id", sort=True):
        first = grp.iloc[0]
        collected = datetime.fromisoformat(first["collected_at"])
        resulted = datetime.fromisoformat(first["resulted_at"])
        tat = int((resulted - collected).total_seconds() // 60)
        hour, weekend = time_features(collected)
        panel = "CBC" if CBC_LOINCS <= set(grp["loinc"]) else "Glucose"
        target = TARGETS[first["care_unit"]]
        rows.append(
            {
                "order_id": order_id,
                "patient_id": first["patient_id"],
                "care_unit": first["care_unit"],
                "panel": panel,
                "hour": hour,
                "weekend": weekend,
                "tat_min": tat,
                "target_min": target,
                "miss": int(tat > target),
            }
        )
    return pd.DataFrame(rows)
