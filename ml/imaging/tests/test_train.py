import csv

import numpy as np
import pytest

from xray import data, train


def test_choose_threshold_uses_given_scores():
    assert train.choose_threshold([0, 0, 1, 1], [0.1, 0.4, 0.35, 0.8]) == pytest.approx(0.35)


def test_evaluate_counts():
    m = train.evaluate(np.array([0, 0, 1, 1, 1]), np.array([0.1, 0.6, 0.4, 0.7, 0.9]), 0.5)
    assert m["confusion"] == {"tn": 1, "fp": 1, "fn": 1, "tp": 2}
    assert m["sensitivity"] == pytest.approx(2 / 3)
    assert m["specificity"] == pytest.approx(1 / 2)
    assert m["accuracy"] == pytest.approx(3 / 5)
    assert m["precision"] == pytest.approx(2 / 3)
    assert m["roc_auc"] == pytest.approx(5 / 6)


def test_bootstrap_ci_is_none_with_one_class():
    y = np.zeros(20, dtype=int)
    assert train.bootstrap_auc_ci(y, np.linspace(0, 1, 20), np.arange(20), n=50) is None


def test_pipeline_writes_outputs(trained, metrics):
    for name in ("model.keras", "metrics.json", "split.csv"):
        assert (trained / name).is_file()
    with open(trained / "split.csv", newline="") as f:
        rows = list(csv.DictReader(f))
    assert len(rows) == (16 + 16 + 6 + 6) * 3
    for split in ("train", "val", "test"):
        assert metrics["splits"][split]["images"] == sum(1 for r in rows if r["split"] == split)
    assert metrics["test"]["roc_auc"] > 0.9
    assert ":" not in "".join(r["path"] for r in rows)  # relative paths only


def test_threshold_comes_from_val(trained, metrics, keras_model, dataset):
    records = data.carve_val(data.scan(dataset))
    val = [r for r in records if r.split == "val"]
    x = np.stack([data.load_image(dataset / r.path, 32) for r in val])
    p = keras_model.predict(x, verbose=0).ravel()
    y = np.array([r.label for r in val])
    assert metrics["threshold"] == pytest.approx(train.choose_threshold(y, p), abs=1e-6)
