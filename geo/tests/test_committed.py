"""The committed data and the committed notebook."""
from pathlib import Path

import nbformat
import shapely

from execute import NOTEBOOK, run
from geocoverage.data import load_municipalities

DATA = Path(__file__).resolve().parents[1] / "data"


def test_committed_data():
    # load_municipalities refuses a code present in only one of the two files.
    munis = load_municipalities(DATA)
    assert len(munis) == 645
    assert munis["code"].is_unique
    assert munis["population_2022_projected"].sum() == 44411238
    assert shapely.coverage_is_valid(munis.geometry.to_numpy())


def outputs(notebook):
    return [output for cell in notebook.cells if cell.cell_type == "code" for output in cell.outputs]


def texts(notebook):
    """The text each code cell shows; stdout chunks are joined, however the kernel split them."""
    return [
        "".join(o.text if o.output_type == "stream" else o.get("data", {}).get("text/plain", "")
                for o in cell.outputs if "image/png" not in o.get("data", {}))
        for cell in notebook.cells if cell.cell_type == "code"
    ]


def test_notebook_executes():
    stored = nbformat.read(NOTEBOOK, as_version=4)
    fresh = run(NOTEBOOK)
    assert [o for o in outputs(fresh) if o.output_type == "error" or o.get("name") == "stderr"] == []
    assert texts(fresh) == texts(stored)
    for notebook in (fresh, stored):
        assert sum("image/png" in o.get("data", {}) for o in outputs(notebook)) == 1
