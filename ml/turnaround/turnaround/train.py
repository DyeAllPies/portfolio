"""Train and compare the models: python -m turnaround.train (run from ml/turnaround)."""

from __future__ import annotations

import argparse
import json
import platform
import random
from pathlib import Path

import joblib
import numpy as np
import pandas as pd
import shap
import sklearn
import xgboost
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import brier_score_loss, log_loss, roc_auc_score
from sklearn.model_selection import StratifiedGroupKFold
from xgboost import XGBClassifier

from .data import COLUMNS, DEFAULT_CSV, FEATURES, as_array, load_orders

SEED = 42
OUT_DIR = Path(__file__).resolve().parent.parent
SPLIT = "StratifiedGroupKFold(n_splits=5, shuffle=True, random_state=42), groups=patient_id"


def make_models() -> dict:
    return {
        "logistic_regression": LogisticRegression(max_iter=1000),
        "xgboost": XGBClassifier(n_estimators=100, max_depth=3, learning_rate=0.1, random_state=42, n_jobs=1),
    }


def reliability(y: np.ndarray, p: np.ndarray, bins: int = 5) -> list[dict]:
    order = np.argsort(p, kind="stable")
    table = []
    for idx in np.array_split(order, bins):
        table.append(
            {
                "mean_predicted": float(p[idx].mean()),
                "observed_rate": float(y[idx].mean()),
                "n": int(len(idx)),
            }
        )
    return table


def cross_validate(orders: pd.DataFrame) -> tuple[dict, np.ndarray]:
    """Out-of-fold probabilities per model and the fold of each order."""
    X = as_array(orders)
    y = orders["miss"].to_numpy()
    splitter = StratifiedGroupKFold(n_splits=5, shuffle=True, random_state=42)
    folds = np.full(len(orders), -1)
    oof = {name: np.zeros(len(orders)) for name in make_models()}
    for k, (train, test) in enumerate(splitter.split(X, y, groups=orders["patient_id"])):
        folds[test] = k
        for name, model in make_models().items():
            model.fit(X[train], y[train])
            oof[name][test] = model.predict_proba(X[test])[:, 1]
    return oof, folds


def fit_final(orders: pd.DataFrame) -> dict:
    X = as_array(orders)
    y = orders["miss"].to_numpy()
    return {name: model.fit(X, y) for name, model in make_models().items()}


def group_shap(values: np.ndarray) -> dict:
    """Mean absolute SHAP per original feature (one-hot columns summed)."""
    col = dict(zip(COLUMNS, np.abs(values).mean(axis=0)))
    return {
        "care_unit": float(sum(v for k, v in col.items() if k.startswith("care_unit_"))),
        "panel": float(sum(v for k, v in col.items() if k.startswith("panel_"))),
        "hour": float(col["hour"]),
        "weekend": float(col["weekend"]),
    }


def explainer_for(name: str, model, X: np.ndarray):
    if name == "logistic_regression":
        return shap.LinearExplainer(model, shap.maskers.Independent(X, max_samples=len(X)))
    return shap.TreeExplainer(model)


def rounded(obj):
    if isinstance(obj, float):
        return round(obj, 6)
    if isinstance(obj, dict):
        return {k: rounded(v) for k, v in obj.items()}
    if isinstance(obj, list):
        return [rounded(v) for v in obj]
    return obj


def run(out_dir: Path = OUT_DIR, data_path: Path = DEFAULT_CSV) -> dict:
    random.seed(SEED)
    np.random.seed(SEED)
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    orders = load_orders(data_path)
    y = orders["miss"].to_numpy()
    X = as_array(orders)
    oof, folds = cross_validate(orders)
    final = fit_final(orders)

    models = {}
    for name, p in oof.items():
        values = np.asarray(explainer_for(name, final[name], X).shap_values(X))
        models[name] = {
            "roc_auc": float(roc_auc_score(y, p)),
            "brier": float(brier_score_loss(y, p)),
            "log_loss": float(log_loss(y, p)),
            "reliability": reliability(y, p),
            "mean_abs_shap": group_shap(values),
        }
    served = "logistic_regression"
    if models["xgboost"]["brier"] < models["logistic_regression"]["brier"]:
        served = "xgboost"

    metrics = {
        "seed": SEED,
        "n_orders": int(len(orders)),
        "n_patients": int(orders["patient_id"].nunique()),
        "miss_rate": float(y.mean()),
        "features": FEATURES,
        "split": SPLIT,
        "versions": {
            "python": platform.python_version(),
            "scikit-learn": sklearn.__version__,
            "xgboost": xgboost.__version__,
            "shap": shap.__version__,
            "pandas": pd.__version__,
        },
        "models": models,
        "served_model": served,
    }
    with open(out_dir / "metrics.json", "w", newline="\n") as f:
        json.dump(rounded(metrics), f, indent=2, sort_keys=True)
        f.write("\n")
    with open(out_dir / "folds.csv", "w", newline="\n") as f:
        f.write("order_id,patient_id,fold\n")
        for oid, pid, k in zip(orders["order_id"], orders["patient_id"], folds):
            f.write(f"{oid},{pid},{k}\n")
    bundle = {"model": final[served], "columns": COLUMNS, "name": served, "background": X}
    joblib.dump(bundle, out_dir / "model.joblib")
    return metrics


def main(argv: list[str] | None = None) -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(OUT_DIR))
    ap.add_argument("--data", default=str(DEFAULT_CSV))
    args = ap.parse_args(argv)
    m = run(Path(args.out), Path(args.data))
    for name, v in m["models"].items():
        print(f"{name}: AUC {v['roc_auc']:.3f} Brier {v['brier']:.3f} log loss {v['log_loss']:.3f}")
    print("served:", m["served_model"])


if __name__ == "__main__":
    main()
