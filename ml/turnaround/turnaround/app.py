"""FastAPI endpoint for the turnaround-risk model."""

from __future__ import annotations

import os
from contextlib import asynccontextmanager
from pathlib import Path
from typing import Literal

import joblib
import numpy as np
import pandas as pd
from fastapi import FastAPI
from pydantic import AwareDatetime, BaseModel

from .data import COLUMNS, TARGETS, as_array, time_features
from .train import explainer_for

NOTE = "Estimate from synthetic data; not a clinical or operational decision."
STATE: dict = {}


def model_dir() -> Path:
    return Path(os.environ.get("TURNAROUND_MODEL_DIR") or Path(__file__).resolve().parent.parent)


@asynccontextmanager
async def lifespan(_app: FastAPI):
    bundle = joblib.load(model_dir() / "model.joblib")
    model = bundle["model"]
    explainer = explainer_for(bundle["name"], model, bundle["background"])
    STATE.update(model=model, name=bundle["name"], explainer=explainer)
    yield
    STATE.clear()


app = FastAPI(title="Turnaround risk (synthetic data)", lifespan=lifespan)


class Order(BaseModel):
    care_unit: Literal["Emergency", "Inpatient", "Outpatient"]
    panel: Literal["CBC", "Glucose"]
    collected_at: AwareDatetime


@app.get("/health")
def health() -> dict:
    return {"status": "ok", "model": STATE["name"]}


@app.post("/predict")
def predict(order: Order) -> dict:
    hour, weekend = time_features(order.collected_at)
    frame = pd.DataFrame([{"care_unit": order.care_unit, "panel": order.panel, "hour": hour, "weekend": weekend}])
    X = as_array(frame)
    risk = float(STATE["model"].predict_proba(X)[0, 1])
    col = dict(zip(COLUMNS, np.asarray(STATE["explainer"].shap_values(X))[0]))
    parts = [
        ("care_unit", order.care_unit, sum(v for k, v in col.items() if k.startswith("care_unit_"))),
        ("panel", order.panel, sum(v for k, v in col.items() if k.startswith("panel_"))),
        ("hour", hour, col["hour"]),
        ("weekend", weekend, col["weekend"]),
    ]
    explanation = [{"feature": f, "value": v, "contribution": float(c)} for f, v, c in parts]
    explanation.sort(key=lambda e: abs(e["contribution"]), reverse=True)
    return {
        "risk": risk,
        "target_min": TARGETS[order.care_unit],
        "model": STATE["name"],
        "explanation": explanation,
        "note": NOTE,
    }
