import json
import sys
from pathlib import Path

import pytest

# synthimaging lives in the imaging module, two levels up from ml/imaging
sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "imaging"))
sys.path.insert(0, str(Path(__file__).resolve().parent))

from synth import make_dataset  # noqa: E402


@pytest.fixture(scope="session")
def dataset(tmp_path_factory):
    return make_dataset(tmp_path_factory.mktemp("kermany"))


@pytest.fixture(scope="session")
def trained(dataset, tmp_path_factory):
    from xray import train

    out = tmp_path_factory.mktemp("trained")
    train.run(dataset, out, img_size=32, alpha=0.35, weights=None, max_epochs=15)
    return out


@pytest.fixture(scope="session")
def metrics(trained):
    return json.loads((trained / "metrics.json").read_text())


@pytest.fixture(scope="session")
def keras_model(trained):
    import keras

    return keras.models.load_model(trained / "model.keras")
