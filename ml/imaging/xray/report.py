"""Score a chest radiograph study and return it as a FHIR R4 DiagnosticReport."""

from __future__ import annotations

import hashlib
from datetime import datetime, timedelta, timezone

import numpy as np

CAVEAT = (
    "The model was trained on paediatric frontal chest radiographs; this image is synthetic "
    "and the score is meaningless."
)


def to_rgb(ds, size: int) -> np.ndarray:
    from PIL import Image

    a = ds.pixel_array.astype("float64")
    lo, hi = a.min(), a.max()
    a = (a - lo) / (hi - lo) * 255.0 if hi > lo else np.zeros_like(a)
    if str(getattr(ds, "PhotometricInterpretation", "MONOCHROME2")) == "MONOCHROME1":
        a = 255.0 - a
    im = Image.fromarray(np.rint(a).astype("uint8"), mode="L").convert("RGB").resize((size, size), Image.BILINEAR)
    return np.asarray(im, dtype=np.float32)


def study_id(uid: str) -> str:
    """The gateway's ImagingStudy id for a StudyInstanceUID."""
    full = "img-" + uid
    if len(full) <= 64:
        return full
    return "img-" + hashlib.sha256(uid.encode("utf-8")).hexdigest()[:32]


def _effective(ds) -> str:
    date = str(ds.StudyDate)
    time = str(getattr(ds, "StudyTime", "") or "").split(".")[0].ljust(6, "0")[:6]
    off = str(getattr(ds, "TimezoneOffsetFromUTC", "") or "+0000")
    sign = -1 if off.startswith("-") else 1
    delta = timedelta(hours=int(off[1:3]), minutes=int(off[3:5])) * sign
    when = datetime.strptime(date + time, "%Y%m%d%H%M%S").replace(tzinfo=timezone(delta))
    return when.isoformat()


def study_report(datasets, model, threshold: float, size: int) -> dict:
    first = datasets[0]
    description = str(first.StudyDescription)
    for ds in datasets:
        if str(ds.Modality) not in ("CR", "DX"):
            raise ValueError(f"not a chest radiograph study: modality {ds.Modality}")
        if "chest" not in str(ds.StudyDescription).lower():
            raise ValueError(f"not a chest radiograph study: {ds.StudyDescription}")
    x = np.stack([to_rgb(ds, size) for ds in datasets])
    scores = np.asarray(model.predict(x, verbose=0)).ravel()
    lines = ["Model output, not a diagnosis."]
    for ds, s in zip(datasets, scores):
        side = "above" if s >= threshold else "below"
        lines.append(f"{ds.SeriesDescription}: pneumonia score {s:.2f} ({side} threshold {threshold:.2f})")
    lines.append("A lateral score is not meaningful: the model was trained on frontal views only.")
    lines.append(CAVEAT)
    code = {"text": description}
    if description == "XR Chest 2 Views":
        code["coding"] = [{"system": "http://loinc.org", "code": "36643-5", "display": description}]
    issuer = str(first.IssuerOfPatientID)
    return {
        "resourceType": "DiagnosticReport",
        "meta": {
            "tag": [
                {
                    "system": "http://terminology.hl7.org/CodeSystem/v3-ObservationValue",
                    "code": "AIAST",
                    "display": "Artificial Intelligence asserted",
                }
            ]
        },
        "status": "preliminary",
        "category": [
            {
                "coding": [
                    {"system": "http://terminology.hl7.org/CodeSystem/v2-0074", "code": "RAD", "display": "Radiology"}
                ]
            }
        ],
        "code": code,
        "subject": {"reference": f"Patient/pat-{issuer}-{first.PatientID}"},
        "imagingStudy": [{"reference": "ImagingStudy/" + study_id(str(first.StudyInstanceUID))}],
        "effectiveDateTime": _effective(first),
        "conclusion": "\n".join(lines),
    }
