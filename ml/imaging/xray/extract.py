"""Extract only the chest radiographs from the downloaded Kermany archive."""

from __future__ import annotations

import re
import zipfile
from pathlib import Path

INNER = "ZhangLabData.zip"
# One whole-name pattern, used with fullmatch. A name with "/" or ".." in the last group
# cannot match: that is the traversal guard and the only filter.
CHEST = re.compile(r"CellData/chest_xray/(train|test)/(NORMAL|PNEUMONIA)/([A-Za-z0-9_.-]+\.jpeg)")


def chest_members(names):
    """The (name, split, class, file) of every chest image among `names`."""
    out = []
    for name in names:
        m = CHEST.fullmatch(name)
        if m:
            out.append((name, m.group(1), m.group(2), m.group(3)))
    return out


def extract_chest(zip_path, dest) -> dict:
    """Write the chest images to dest/<split>/<class>/<file>; return {(split, class): count}."""
    dest = Path(dest)
    counts: dict = {}
    with zipfile.ZipFile(zip_path) as outer:
        if INNER not in outer.namelist():
            raise ValueError(f"{INNER} not found in {zip_path}")
        with outer.open(INNER) as raw, zipfile.ZipFile(raw) as inner:
            infos = {i.filename: i for i in inner.infolist()}
            wanted = chest_members(infos)
            # Ascending header offset: a backward seek restarts the deflate stream.
            wanted.sort(key=lambda w: infos[w[0]].header_offset)
            for name, split, cls, fname in wanted:
                info = infos[name]
                target = dest / split / cls / fname
                counts[(split, cls)] = counts.get((split, cls), 0) + 1
                if target.is_file() and target.stat().st_size == info.file_size:
                    continue
                target.parent.mkdir(parents=True, exist_ok=True)
                with inner.open(info) as src, open(target, "wb") as out:
                    while chunk := src.read(1 << 20):
                        out.write(chunk)
    return counts
