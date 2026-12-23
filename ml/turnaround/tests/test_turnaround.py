import csv
import json
import math
from collections import defaultdict
from datetime import datetime
from pathlib import Path, PurePosixPath

import joblib

from turnaround.data import FEATURES, _default_csv, load_orders, time_features
from turnaround.train import explainer_for

ROOT = Path(__file__).resolve().parent.parent
WEEKDAY = "2026-11-10T10:00:00-03:00"
SATURDAY = "2026-11-07T10:00:00-03:00"


def body(unit="Emergency", panel="CBC", at=WEEKDAY):
    return {"care_unit": unit, "panel": panel, "collected_at": at}


def test_default_csv_in_the_image_layout():
    assert _default_csv(PurePosixPath("/app/turnaround/data.py")).as_posix() == "analytics/results.csv"
    assert _default_csv(PurePosixPath("/r/ml/turnaround/turnaround/data.py")).as_posix() == "/r/analytics/results.csv"


def test_load_orders_counts_and_label():
    orders = load_orders()
    assert len(orders) == 400
    assert orders["patient_id"].nunique() == 80
    assert round(orders["miss"].mean(), 2) == 0.45


def test_weekend_and_hour_use_the_offset_not_utc():
    assert time_features(datetime.fromisoformat("2026-11-07T22:30:00-03:00")) == (22, 1)
    assert time_features(datetime.fromisoformat("2026-11-06T22:30:00-03:00")) == (22, 0)


def test_no_patient_spans_two_folds(trained):
    with open(trained / "folds.csv", newline="") as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == 400
    folds = defaultdict(set)
    for r in rows:
        folds[r["patient_id"]].add(r["fold"])
    assert len(folds) == 80
    assert all(len(v) == 1 for v in folds.values())


def test_features_exclude_outcome_columns():
    assert not {"tat_min", "target_min", "resulted_at", "miss"} & set(FEATURES)


def close(a, b):
    if isinstance(a, dict):
        return a.keys() == b.keys() and all(close(a[k], b[k]) for k in a)
    if isinstance(a, list):
        return len(a) == len(b) and all(close(x, y) for x, y in zip(a, b))
    if isinstance(a, float):
        return abs(a - b) <= 1e-4
    return a == b


def test_metrics_and_folds_reproduce(trained):
    assert (trained / "folds.csv").read_bytes() == (ROOT / "folds.csv").read_bytes()
    fresh = json.loads((trained / "metrics.json").read_text())
    committed = json.loads((ROOT / "metrics.json").read_text())
    fresh.pop("versions")
    committed.pop("versions")
    assert close(fresh, committed)


def test_served_model_has_lowest_brier(metrics):
    brier = {k: v["brier"] for k, v in metrics["models"].items()}
    expected = "xgboost" if brier["xgboost"] < brier["logistic_regression"] else "logistic_regression"
    assert metrics["served_model"] == expected


def test_predict_contract(client, trained, metrics):
    r = client.post("/predict", json=body("Inpatient", "Glucose", SATURDAY))
    assert r.status_code == 200
    out = r.json()
    assert 0 <= out["risk"] <= 1
    assert out["target_min"] == 180
    assert out["model"] == metrics["served_model"]
    ex = out["explanation"]
    assert len(ex) == 4
    mags = [abs(e["contribution"]) for e in ex]
    assert mags == sorted(mags, reverse=True)
    # the unsorted order (care_unit, panel, hour, weekend) must differ from the sorted one
    assert [e["feature"] for e in ex] != FEATURES
    if metrics["served_model"] != "logistic_regression":
        return
    bundle = joblib.load(trained / "model.joblib")
    base = float(explainer_for(bundle["name"], bundle["model"], bundle["background"]).expected_value)
    logit = math.log(out["risk"] / (1 - out["risk"]))
    assert abs(sum(e["contribution"] for e in ex) + base - logit) < 1e-6


def test_predict_rejects_bad_input(client):
    assert client.post("/predict", json=body(unit="Cardiology")).status_code == 422
    assert client.post("/predict", json=body(panel="Lipids")).status_code == 422
    assert client.post("/predict", json=body(at="2026-11-10T10:00:00")).status_code == 422


def test_outpatient_riskier_than_emergency(client):
    out = client.post("/predict", json=body("Outpatient")).json()["risk"]
    emer = client.post("/predict", json=body("Emergency")).json()["risk"]
    assert out > emer
