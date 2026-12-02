"""Tiny synthetic JPEGs in the Kermany layout (all synthetic: random noise, no real image)."""

from pathlib import Path

import numpy as np
from PIL import Image

PER_PATIENT = 3
PATIENTS = {"train": 16, "test": 6}  # per class
SIZE = 40


def make_dataset(root, seed: int = 0) -> Path:
    root = Path(root)
    rng = np.random.default_rng(seed)
    pid = 1
    for split in ("train", "test"):
        for cls in ("NORMAL", "PNEUMONIA"):
            d = root / split / cls
            d.mkdir(parents=True, exist_ok=True)
            for k in range(PATIENTS[split]):
                kind = "NORMAL" if cls == "NORMAL" else ("BACTERIA" if k % 2 == 0 else "VIRUS")
                for i in range(1, PER_PATIENT + 1):
                    lo, hi = (0, 90) if cls == "NORMAL" else (140, 255)
                    arr = rng.integers(lo, hi, size=(SIZE, SIZE), dtype=np.uint8)
                    Image.fromarray(arr, mode="L").save(d / f"{kind}-{pid}-{i:04d}.jpeg", quality=95)
                pid += 1
    (root / "train" / "NORMAL" / ".DS_Store").write_bytes(b"\x00junk")
    (root / "train" / "PNEUMONIA" / "notes.txt").write_text("not an image\n")
    return root
