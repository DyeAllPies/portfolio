# Chest X-ray classifier

Classifies chest radiographs as normal or pneumonia with TensorFlow, trained on
a public paediatric dataset, and scores the synthetic CR studies of the
`imaging/` module, returning each as a FHIR R4 `DiagnosticReport` that is
marked as model output.

**Every sample in this repository is synthetic, except the Kermany images,
which are a public de-identified dataset cited below.** The studies the model
is applied to come from `imaging/synthimaging`; the test images are random
noise. No Kermany image is committed: the repository holds only the split list
(`split.csv`) and the numbers (`metrics.json`).

## Dataset and licence

Kermany D, Goldbaum M, Cai W et al. *Identifying Medical Diagnoses and
Treatable Diseases by Image-Based Deep Learning.* Cell. 2018; 172(5):1122-1131.
doi:10.1016/j.cell.2018.02.010. The data is Mendeley Data record `rscbjbr9sj`
(version 3, published 2018-06-01), DOI `10.17632/rscbjbr9sj.3`, licence
**CC BY 4.0** (http://creativecommons.org/licenses/by/4.0). The record's
description says the images are "made available for use in research only" and
asks for the citation above; this module is research and demonstration code,
not a medical device.

The archive holds the chest radiographs (`CellData/chest_xray`, 5856 images of
paediatric patients) and an OCT set that this module does not use. `extract`
reads only the chest `.jpeg` members. There is no `val` directory in it.

## Split

- Test: the dataset's own `test` folder, 624 images of 431 patients.
- Validation: carved from `train` by patient, `StratifiedGroupKFold(n_splits=7,
  shuffle=True, random_state=42)` with the label as class and the patient (the
  middle number of the file name) as group; fold 0 is validation. A patient is
  never in two splits, so the several images of one patient cannot leak.
- `split.csv` lists the split of every image by its path relative to the data
  folder; `tests/test_real.py` recomputes it from the files and compares.

| split | images | patients | normal | pneumonia |
|---|---|---|---|---|
| train | 4485 | 2272 | 1156 | 3329 |
| val | 747 | 378 | 193 | 554 |
| test | 624 | 431 | 234 | 390 |

## Model

Frozen ImageNet MobileNetV2 (width 1.0, 224x224 input, average-pooled
features) followed by a linear head: a standardising layer (mean and standard
deviation of the training features, the deviation floored at 1 % of the
largest), dropout 0.2 and one sigmoid unit. There is no fine-tuning: the base
runs once per image and the head trains on cached features (Adam 1e-3, class
weights, early stopping on validation AUC). The served model, `model.keras`,
is the whole chain from a 0..255 image. It is not committed; `train` rebuilds
it.

The threshold is the score that maximises sensitivity + specificity - 1 on the
validation set. The test set is scored once, at that threshold.

## Results

From `metrics.json` (seed 42, threshold 0.092):

| set | ROC AUC | accuracy | sensitivity | specificity | precision | Brier |
|---|---|---|---|---|---|---|
| validation | 0.995 | 0.979 | 0.987 | 0.953 | 0.984 | 0.052 |
| test | 0.972 | 0.867 | 1.000 | 0.645 | 0.825 | 0.061 |

Test confusion matrix: 390 true positives, 83 false positives, 151 true
negatives, 0 false negatives. The majority-class baseline (always pneumonia)
has test accuracy 0.625. The test AUC has a 95 % interval of 0.960 to 0.983
(1000 bootstrap resamples of the 431 test patients, seed 42). The reliability
tables are in `metrics.json`.

The threshold was chosen on validation, where specificity is high; on the
test set it gives up much of it (0.645). The test set comes from a different
sample of patients than the validation fold, and the gap is reported as it is.
Two runs on the same machine gave identical `metrics.json` numbers.

## Commands

From `ml/imaging`, with the dependencies installed (`pip install -r
requirements.txt`; Python 3.13 and tensorflow-cpu 2.22.0 were used):

```
python -m xray extract --zip <rscbjbr9sj-3.zip> --dest <dir>   # chest images only, about 1.2 GB, ~3 min
KERMANY_DIR=<dir> XRAY_BASE_WEIGHTS=<mobilenet_v2_1.0_224_no_top.h5> python -m xray train
python -m xray report --model . --synthetic ACC7001            # prints a DiagnosticReport
python -m xray report --model . --dicom pa.dcm lat.dcm
python -m pytest -q
```

`XRAY_BASE_WEIGHTS` is the Keras ImageNet weights file of MobileNetV2 without
its top; pass `imagenet` there instead to let Keras download it. `train` takes
about 4 minutes on a CPU (feature extraction of 5856 images dominates).
`--synthetic` builds the study with `synthimaging.generate`; fetching a study
from Orthanc is not done here.

The tests use synthetic images only (tiny noise JPEGs in the Kermany layout,
and the imaging module's synthetic studies). With `KERMANY_DIR` set, one more
test checks `split.csv` against the extracted files.

## The report

`study_report` accepts a study whose instances are all `CR` or `DX` and whose
description contains "chest", and refuses anything else (a CT head study, a
hand radiograph) with a `ValueError`. It scores every instance and returns:

- `resourceType` `DiagnosticReport`, `status` `preliminary`, tagged
  `AIAST` (Artificial Intelligence asserted), category `RAD`;
- `code` with the study description and, for `XR Chest 2 Views`, LOINC 36643-5;
- `subject` `Patient/pat-<issuer>-<patient id>` and `imagingStudy`
  `ImagingStudy/<id>` with the id rule the gateway uses;
- `effectiveDateTime` from the study date, time and UTC offset;
- `conclusion`: "Model output, not a diagnosis.", one line per instance with
  its score and the threshold, and the caveats.

There is no `performer` (R4 does not allow a Device there) and no `issued`:
the output is deterministic.

## What the model can and cannot claim

- It is trained on paediatric (about 1 to 5 years) frontal radiographs from one
  centre. It makes no claim for adults, other scanners or other projections.
- The test patients are independent of the training patients, but they come
  from the same source, so the test numbers say nothing about another hospital.
- Scores on the imaging module's synthetic 64x64 pictures are a demonstration
  of the pipeline only; the score of a synthetic picture is meaningless, and a
  lateral view is outside the training domain.
- The report is model output, not a diagnosis. Its shape is checked by the
  tests only: it has not been run through a FHIR validator or the gateway.
- Sensitivity 1.0 on the test set comes with specificity 0.645: at this
  threshold it flags a third of the normal images.
