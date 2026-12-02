import io
import zipfile

import pytest

from xray import extract


def make_outer(path, members, inner=True):
    ibuf = io.BytesIO()
    with zipfile.ZipFile(ibuf, "w", zipfile.ZIP_DEFLATED) as z:
        for name, body in members.items():
            z.writestr(name, body)
    with zipfile.ZipFile(path, "w") as outer:
        outer.writestr(extract.INNER if inner else "other.zip", ibuf.getvalue())
    return path


CHEST = "CellData/chest_xray"


def test_extract_only_chest_members(tmp_path):
    zp = make_outer(
        tmp_path / "o.zip",
        {
            f"{CHEST}/train/NORMAL/NORMAL-1-0001.jpeg": b"a",
            f"{CHEST}/train/PNEUMONIA/BACTERIA-2-0001.jpeg": b"bb",
            f"{CHEST}/test/PNEUMONIA/VIRUS-3-0001.jpeg": b"ccc",
            "CellData/OCT/train/NORMAL/NORMAL-9-1.jpeg": b"oct",
            f"{CHEST}/train/NORMAL/.DS_Store": b"junk",
            "CellData/code/x.py": b"print(1)",
        },
    )
    dest = tmp_path / "d"
    counts = extract.extract_chest(zp, dest)
    assert counts == {("train", "NORMAL"): 1, ("train", "PNEUMONIA"): 1, ("test", "PNEUMONIA"): 1}
    found = sorted(p.relative_to(dest).as_posix() for p in dest.rglob("*") if p.is_file())
    assert found == [
        "test/PNEUMONIA/VIRUS-3-0001.jpeg",
        "train/NORMAL/NORMAL-1-0001.jpeg",
        "train/PNEUMONIA/BACTERIA-2-0001.jpeg",
    ]
    assert (dest / "train/PNEUMONIA/BACTERIA-2-0001.jpeg").read_bytes() == b"bb"
    # a second run skips what is there and returns the same counts
    assert extract.extract_chest(zp, dest) == counts


def test_extract_refuses_traversal(tmp_path):
    zp = make_outer(tmp_path / "o.zip", {f"{CHEST}/train/NORMAL/../../../evil.jpeg": b"x"})
    dest = tmp_path / "d"
    assert extract.extract_chest(zp, dest) == {}
    assert not (tmp_path / "evil.jpeg").exists()
    assert not dest.exists() or not list(dest.rglob("*.jpeg"))


def test_extract_needs_inner_zip(tmp_path):
    zp = make_outer(tmp_path / "o.zip", {"a.txt": b"x"}, inner=False)
    with pytest.raises(ValueError):
        extract.extract_chest(zp, tmp_path / "d")
