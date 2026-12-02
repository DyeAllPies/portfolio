"""Train the head on frozen features: python -m xray train (run from ml/imaging)."""

from __future__ import annotations

import json
import platform
from pathlib import Path

import numpy as np
import sklearn
from sklearn.metrics import roc_auc_score

from . import data, model

SEED = 42
OUT_DIR = Path(__file__).resolve().parent.parent


def choose_threshold(y, p) -> float:
    """The p maximising sensitivity + specificity - 1 (rule: score >= p); ties go to the lowest p."""
    y = np.asarray(y)
    p = np.asarray(p)
    pos, neg = y == 1, y == 0
    best_t, best_j = None, -2.0
    for t in np.unique(p):
        hit = p >= t
        j = hit[pos].mean() + (~hit)[neg].mean() - 1.0
        if j > best_j:
            best_t, best_j = float(t), float(j)
    return best_t


def reliability(y, p, bins: int = 5) -> list[dict]:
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


def evaluate(y, p, threshold: float) -> dict:
    y = np.asarray(y)
    p = np.asarray(p)
    hit = p >= threshold
    tp = int((hit & (y == 1)).sum())
    fp = int((hit & (y == 0)).sum())
    fn = int((~hit & (y == 1)).sum())
    tn = int((~hit & (y == 0)).sum())
    return {
        "roc_auc": float(roc_auc_score(y, p)),
        "accuracy": (tp + tn) / len(y),
        "sensitivity": tp / (tp + fn) if tp + fn else 0.0,
        "specificity": tn / (tn + fp) if tn + fp else 0.0,
        "precision": tp / (tp + fp) if tp + fp else 0.0,
        "brier": float(np.mean((p - y) ** 2)),
        "confusion": {"tn": tn, "fp": fp, "fn": fn, "tp": tp},
        "reliability": reliability(y, p),
    }


def bootstrap_auc_ci(y, p, patients, n: int = 1000, seed: int = 42):
    """95 % interval of the AUC over resampled patients; None when fewer than 10 resamples are usable."""
    y = np.asarray(y)
    p = np.asarray(p)
    patients = np.asarray(patients)
    rng = np.random.default_rng(seed)
    ids = np.unique(patients)
    rows = {i: np.flatnonzero(patients == i) for i in ids}
    aucs = []
    for _ in range(n):
        pick = rng.choice(ids, size=len(ids), replace=True)
        idx = np.concatenate([rows[i] for i in pick])
        if len(np.unique(y[idx])) < 2:
            continue
        aucs.append(roc_auc_score(y[idx], p[idx]))
    if len(aucs) < 10:
        return None
    lo, hi = np.percentile(aucs, [2.5, 97.5])
    return [float(lo), float(hi)]


def features(extractor, root, records, img_size: int, batch: int = 64) -> np.ndarray:
    root = Path(root)
    out = []
    for i in range(0, len(records), batch):
        chunk = records[i : i + batch]
        x = np.stack([data.load_image(root / r.path, img_size) for r in chunk])
        out.append(extractor.predict(x, verbose=0))
    return np.concatenate(out)


def rounded(obj):
    if isinstance(obj, float):
        return round(obj, 6)
    if isinstance(obj, dict):
        return {k: rounded(v) for k, v in obj.items()}
    if isinstance(obj, (list, tuple)):
        return [rounded(v) for v in obj]
    return obj


def counts(records) -> dict:
    return {
        "images": len(records),
        "patients": len({r.patient for r in records}),
        "normal": sum(1 for r in records if r.label == 0),
        "pneumonia": sum(1 for r in records if r.label == 1),
    }


def run(data_dir, out_dir=OUT_DIR, img_size: int = 224, alpha: float = 1.0, weights=None, max_epochs: int = 30) -> dict:
    import keras
    import tensorflow as tf

    keras.utils.set_random_seed(SEED)
    data_dir, out_dir = Path(data_dir), Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    records = data.carve_val(data.scan(data_dir), seed=SEED, folds=7)
    base = model.build_base(img_size, alpha, weights)
    extractor = model.build_extractor(base, img_size)
    F = features(extractor, data_dir, records, img_size)
    y = np.array([r.label for r in records])
    split = np.array([r.split for r in records])
    tr, va, te = (split == "train"), (split == "val"), (split == "test")

    mean = F[tr].mean(0)
    std = F[tr].std(0)
    scale = np.maximum(std, 0.01 * std.max())
    head = model.build_head(mean, scale)
    head.compile(optimizer=keras.optimizers.Adam(1e-3), loss="binary_crossentropy", metrics=[keras.metrics.AUC(name="auc")])
    head.fit(
        F[tr],
        y[tr],
        validation_data=(F[va], y[va]),
        epochs=max_epochs,
        batch_size=64,
        class_weight=data.class_weights(y[tr]),
        callbacks=[keras.callbacks.EarlyStopping(monitor="val_auc", mode="max", patience=5, restore_best_weights=True)],
        verbose=0,
    )
    p = head.predict(F, verbose=0).ravel()
    threshold = choose_threshold(y[va], p[va])
    patients = np.array([r.patient for r in records])
    test_majority = max(float((y[te] == 0).mean()), float((y[te] == 1).mean()))
    weights_name = weights if weights in (None, "imagenet") else Path(weights).name

    metrics = {
        "seed": SEED,
        "split": data.SPLIT_RULE,
        "splits": {name: counts([r for r in records if r.split == name]) for name in ("train", "val", "test")},
        "config": {
            "img_size": img_size,
            "alpha": alpha,
            "base_weights": weights_name,
            "head": "standardise, dropout 0.2, dense 1 sigmoid",
            "optimizer": "adam 1e-3",
            "batch": 64,
            "max_epochs": max_epochs,
            "early_stopping": "val_auc, patience 5",
        },
        "threshold": float(threshold),
        "val": evaluate(y[va], p[va], threshold),
        "test": evaluate(y[te], p[te], threshold),
        "test_majority_class_accuracy": test_majority,
        "test_auc_ci95": bootstrap_auc_ci(y[te], p[te], patients[te]),
        "versions": {
            "python": platform.python_version(),
            "tensorflow": tf.__version__,
            "keras": keras.__version__,
            "scikit-learn": sklearn.__version__,
            "numpy": np.__version__,
        },
    }
    full = model.assemble(extractor, head)
    full.save(out_dir / "model.keras")
    with open(out_dir / "metrics.json", "w", newline="\n") as f:
        json.dump(rounded(metrics), f, indent=2, sort_keys=True)
        f.write("\n")
    data.write_split(records, out_dir / "split.csv")
    return metrics
