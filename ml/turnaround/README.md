# Turnaround-risk model

Predicts whether a lab order will miss its turnaround target, from the orders in
`analytics/results.csv`. Two models are compared under grouped cross-validation
(logistic regression and XGBoost), with calibration tables and SHAP
explanations, and the better-calibrated one is served behind FastAPI.

**All data is synthetic.** The orders, patients and timestamps come from
`analytics/generate.py`; nothing here comes from a real laboratory.

## Data and label

One row per order (400 orders, 80 patients). Features: `care_unit`, `panel`
(CBC when the order has the three CBC LOINCs 718-7, 6690-2 and 777-3, else
Glucose), `hour` and `weekend` of the collection time, read in the offset the
timestamp carries (no UTC conversion). The label is `miss`: turnaround in whole
minutes (resulted minus collected, floor) above the unit's target (Emergency 60,
Inpatient 180, Outpatient 240). The outcome columns (`resulted_at`, `tat_min`,
`target_min`, `miss`) are never features. 180 of 400 orders miss (0.45).

## Run

From `ml/turnaround`:

```
python -m venv .venv
.venv/Scripts/python -m pip install -r requirements.txt   # .venv/bin/python on Linux/macOS
.venv/Scripts/python -m turnaround.train                   # writes model.joblib, metrics.json, folds.csv
.venv/Scripts/python -m pytest -q
.venv/Scripts/python -m uvicorn turnaround.app:app --port 8100
```

Then open http://localhost:8100/docs, or:

```
curl -s -X POST localhost:8100/predict -H "Content-Type: application/json" \
  -d '{"care_unit":"Outpatient","panel":"CBC","collected_at":"2026-11-10T07:54:00-03:00"}'
```

`GET /health` returns the status and the served model. `POST /predict` takes
`care_unit` (Emergency, Inpatient, Outpatient), `panel` (CBC, Glucose) and
`collected_at` (ISO 8601 with an offset; without one the request is rejected
with 422). It returns `risk` (probability of a miss), `target_min`, `model`,
`explanation` (SHAP contributions in log-odds per feature, largest first) and a
`note`. `docker compose up --build ml` serves the same on port 8100.
The image carries no CSV: only training reads `analytics/results.csv`, and `--data` points it elsewhere.

Training is seeded (42) and the committed `metrics.json` and `folds.csv` are
reproduced byte for byte on the same machine; the tests compare a fresh run
with them (floats to 1e-4, library versions excluded). `folds.csv` lists the
fold of every order; `StratifiedGroupKFold` with `patient_id` as the group keeps
each patient in one fold.

## Results

Out-of-fold, 5 folds, seed 42 (from `metrics.json`):

| model | ROC AUC | Brier | log loss |
|---|---|---|---|
| logistic regression | 0.739 | 0.197 | 0.576 |
| XGBoost (100 trees, depth 3) | 0.704 | 0.221 | 0.638 |

The model with the lower Brier score is served, with no recalibration: here
that is logistic regression. Mean absolute SHAP per feature, both models fitted
on all 400 orders:

| model | care_unit | weekend | hour | panel |
|---|---|---|---|---|
| logistic regression | 0.944 | 0.628 | 0.092 | 0.034 |
| XGBoost | 0.965 | 0.733 | 0.238 | 0.079 |

The reliability tables (five equal-count bins of predicted risk) are in
`metrics.json`.

## What the model can and cannot claim

- It is trained on 400 synthetic orders whose turnaround `analytics/generate.py`
  drew from a unit-specific distribution (Emergency mean 45 min, Inpatient 120,
  Outpatient 240, times 1.4 on weekends). It recovers that known generator and
  says nothing about a real laboratory.
- It has four features. The explanation is SHAP over those four features: it
  shows how the fitted model reaches a number, not what causes a delay.
- The comparison is stated as measured: logistic regression is at least as good
  as XGBoost here, on every metric in the table. With four features and 400
  orders that is unsurprising.
- Out-of-fold AUC of 0.74 is modest. No claim of clinical or operational
  validity is made; the response carries a note saying so.
