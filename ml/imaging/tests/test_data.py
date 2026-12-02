import numpy as np
import pytest

from xray import data


def test_parse_name():
    assert data.parse_name("BACTERIA-12-0003.jpeg") == (1, "BACTERIA", 12)
    assert data.parse_name("VIRUS-7-0001.jpeg") == (1, "VIRUS", 7)
    assert data.parse_name("NORMAL-345-0002.jpeg") == (0, "NORMAL", 345)
    with pytest.raises(ValueError):
        data.parse_name("notes.txt")


def test_scan_ignores_other_files(dataset):
    (dataset / "val" / "NORMAL").mkdir(parents=True, exist_ok=True)
    (dataset / "val" / "NORMAL" / "NORMAL-9999-0001.jpeg").write_bytes(b"x")
    records = data.scan(dataset)
    assert len(records) == (16 + 16 + 6 + 6) * 3
    assert all(r.path.endswith(".jpeg") for r in records)
    assert {r.split for r in records} == {"train", "test"}
    assert all(r.path.startswith(("train/", "test/")) for r in records)
    assert [r.path for r in records] == sorted(r.path for r in records)


def test_carve_val_has_no_patient_overlap(dataset):
    records = data.carve_val(data.scan(dataset))
    by = {s: {r.patient for r in records if r.split == s} for s in ("train", "val", "test")}
    assert by["train"].isdisjoint(by["val"])
    assert by["train"].isdisjoint(by["test"])
    assert by["val"].isdisjoint(by["test"])
    val = [r for r in records if r.split == "val"]
    assert {r.label for r in val} == {0, 1}
    assert len(val) == 15  # 5 patients of 3 images
    assert all(r.split == "test" for r in records if r.path.startswith("test/"))


def test_carve_val_is_deterministic(dataset):
    records = data.scan(dataset)
    a = data.carve_val(records)
    assert a == data.carve_val(records)
    other = data.carve_val(records, seed=7)
    assert {r.path for r in a if r.split == "val"} != {r.path for r in other if r.split == "val"}


def test_class_weights():
    w = data.class_weights(np.array([0] * 10 + [1] * 30))
    assert w[0] == pytest.approx(2.0)
    assert w[1] == pytest.approx(40 / 60)
