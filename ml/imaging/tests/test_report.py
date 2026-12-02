import copy

import numpy as np
import pytest
from synthimaging.generate import ORDERS, build_study

from xray import report


def study(acc):
    return build_study(next(o for o in ORDERS if o.accession == acc))


def test_to_rgb_scales_and_inverts():
    ds = study("ACC7001")[0]
    assert report.to_rgb(ds, 32).shape == (32, 32, 3)
    rgb = report.to_rgb(ds, 64)  # native size: no resampling, the extremes survive
    assert rgb.dtype == np.float32
    assert rgb.min() == 0 and rgb.max() == 255
    assert np.array_equal(rgb[..., 0], rgb[..., 1])
    mono1 = copy.deepcopy(ds)
    mono1.PhotometricInterpretation = "MONOCHROME1"
    assert np.allclose(report.to_rgb(mono1, 64), 255 - rgb)


def test_study_id_hashes_long_uids():
    assert report.study_id("2.25.1") == "img-2.25.1"
    long = "2.25." + "1" * 80
    assert len(report.study_id(long)) == 4 + 32


def test_report_for_cr_study(keras_model, metrics):
    ds = study("ACC7001")
    r = report.study_report(ds, keras_model, metrics["threshold"], 32)
    assert r["resourceType"] == "DiagnosticReport"
    assert r["status"] == "preliminary"
    assert r["meta"]["tag"][0]["code"] == "AIAST"
    assert r["category"][0]["coding"][0]["code"] == "RAD"
    assert r["code"]["text"] == "XR Chest 2 Views"
    assert r["code"]["coding"][0] == {"system": "http://loinc.org", "code": "36643-5", "display": "XR Chest 2 Views"}
    assert r["subject"] == {"reference": "Patient/pat-SYNTHMRN-SYN000123"}
    assert r["imagingStudy"] == [{"reference": "ImagingStudy/img-" + str(ds[0].StudyInstanceUID)}]
    assert r["effectiveDateTime"] == "2026-11-30T10:00:00+00:00"
    assert "performer" not in r and "issued" not in r
    lines = r["conclusion"].split("\n")
    assert lines[0] == "Model output, not a diagnosis."
    scored = [ln for ln in lines if "pneumonia score" in ln]
    assert len(scored) == 2
    assert "synthetic" in lines[-1]


def test_report_scores_every_instance(keras_model, metrics):
    r = report.study_report(study("ACC7001"), keras_model, metrics["threshold"], 32)
    lines = r["conclusion"].split("\n")
    assert any(ln.startswith("PA: pneumonia score ") for ln in lines)
    assert any(ln.startswith("LAT: pneumonia score ") for ln in lines)


def test_report_refuses_ct(keras_model, metrics):
    with pytest.raises(ValueError):
        report.study_report(study("ACC7002"), keras_model, metrics["threshold"], 32)
    ds = copy.deepcopy(study("ACC7001"))
    for d in ds:
        d.Modality = "CT"
    with pytest.raises(ValueError):
        report.study_report(ds, keras_model, metrics["threshold"], 32)


def test_report_refuses_non_chest_cr(keras_model, metrics):
    ds = copy.deepcopy(study("ACC7001"))
    for d in ds:
        d.StudyDescription = "XR Hand 2 Views"
    with pytest.raises(ValueError):
        report.study_report(ds, keras_model, metrics["threshold"], 32)


def test_report_is_deterministic(keras_model, metrics):
    a = report.study_report(study("ACC7001"), keras_model, metrics["threshold"], 32)
    b = report.study_report(study("ACC7001"), keras_model, metrics["threshold"], 32)
    assert a == b
