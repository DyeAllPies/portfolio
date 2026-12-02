import json

import pytest
from fastapi.testclient import TestClient

from turnaround import train


@pytest.fixture(scope="session")
def trained(tmp_path_factory):
    out = tmp_path_factory.mktemp("trained")
    train.run(out)
    return out


@pytest.fixture(scope="session")
def metrics(trained):
    return json.loads((trained / "metrics.json").read_text())


@pytest.fixture(scope="session")
def client(trained):
    mp = pytest.MonkeyPatch()
    mp.setenv("TURNAROUND_MODEL_DIR", str(trained))
    from turnaround.app import app

    with TestClient(app) as c:
        yield c
    mp.undo()
