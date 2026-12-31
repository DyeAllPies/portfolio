"""Run coverage.ipynb. `python execute.py` rewrites it in place with fresh outputs."""
from pathlib import Path

import nbformat
from nbclient import NotebookClient

HERE = Path(__file__).resolve().parent
NOTEBOOK = HERE / "coverage.ipynb"


def run(path):
    notebook = nbformat.read(path, as_version=4)
    client = NotebookClient(
        notebook,
        kernel_name="python3",
        timeout=300,
        record_timing=False,
        resources={"metadata": {"path": str(HERE)}},
    )
    return client.execute()


if __name__ == "__main__":
    NOTEBOOK.write_text(nbformat.writes(run(NOTEBOOK)).rstrip("\n") + "\n", encoding="utf-8", newline="\n")
