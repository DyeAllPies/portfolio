"""Kermany file names, the patient-grouped split and image loading."""

from __future__ import annotations

import re
from dataclasses import dataclass, replace
from pathlib import Path

import numpy as np
from sklearn.model_selection import StratifiedGroupKFold

LABELS = {0: "NORMAL", 1: "PNEUMONIA"}
NAME = re.compile(r"^(NORMAL|BACTERIA|VIRUS)-(\d+)-(\d+)\.jpeg$")
SPLIT_RULE = "train rows: StratifiedGroupKFold(n_splits=7, shuffle=True, random_state=42), groups=patient, fold 0 is val; test is the dataset's own"


@dataclass(frozen=True)
class Record:
    path: str
    label: int
    kind: str
    patient: int
    split: str


def parse_name(name: str) -> tuple[int, str, int]:
    m = NAME.match(name)
    if not m:
        raise ValueError(f"not a Kermany chest file name: {name}")
    kind = m.group(1)
    return (0 if kind == "NORMAL" else 1), kind, int(m.group(2))


def scan(root) -> list[Record]:
    root = Path(root)
    out = []
    for split in ("train", "test"):
        for cls in ("NORMAL", "PNEUMONIA"):
            for f in sorted((root / split / cls).glob("*.jpeg")):
                label, kind, patient = parse_name(f.name)
                out.append(Record(f"{split}/{cls}/{f.name}", label, kind, patient, split))
    return sorted(out, key=lambda r: r.path)


def carve_val(records: list[Record], seed: int = 42, folds: int = 7) -> list[Record]:
    train_idx = [i for i, r in enumerate(records) if r.split == "train"]
    y = np.array([records[i].label for i in train_idx])
    groups = np.array([records[i].patient for i in train_idx])
    splitter = StratifiedGroupKFold(n_splits=folds, shuffle=True, random_state=seed)
    _, val = next(iter(splitter.split(np.zeros(len(train_idx)), y, groups=groups)))
    val_idx = {train_idx[j] for j in val}
    return [replace(r, split="val") if i in val_idx else r for i, r in enumerate(records)]


def class_weights(y) -> dict:
    y = np.asarray(y)
    n = len(y)
    return {0: n / (2 * int((y == 0).sum())), 1: n / (2 * int((y == 1).sum()))}


def write_split(records: list[Record], path) -> None:
    with open(path, "w", newline="\n") as f:
        f.write("path,label,kind,patient,split\n")
        for r in sorted(records, key=lambda r: r.path):
            f.write(f"{r.path},{r.label},{r.kind},{r.patient},{r.split}\n")


def load_image(file, size: int) -> np.ndarray:
    from PIL import Image

    with Image.open(file) as im:
        im = im.convert("RGB").resize((size, size), Image.BILINEAR)
        return np.asarray(im, dtype=np.float32)
