import io
import re
from pathlib import Path

import pydicom

from synthimaging.generate import ORDERS, build_study, to_bytes

SAMPLE = Path(__file__).resolve().parents[2] / "gateway" / "samples" / "oru_r01_cbc_glucose.hl7"


def by_accession(acc):
    return next(o for o in ORDERS if o.accession == acc)


def uids(ds):
    return ds.StudyInstanceUID, ds.SeriesInstanceUID, ds.SOPInstanceUID


def test_uids_are_deterministic_and_valid():
    for order in ORDERS:
        first = [uids(ds) for ds in build_study(order)]
        assert first == [uids(ds) for ds in build_study(order)]
        for uid in (u for triple in first for u in triple):
            assert uid.startswith("2.25.")
            assert re.fullmatch(r"[0-9.]+", uid)
            assert len(uid) <= 64


def test_study_structure():
    cr = build_study(by_accession("ACC7001"))
    assert len(cr) == 2
    assert len({ds.SeriesInstanceUID for ds in cr}) == 2
    ct = build_study(by_accession("ACC7002"))
    assert len(ct) == 3
    assert len({ds.SeriesInstanceUID for ds in ct}) == 1
    for study in (cr, ct):
        assert len({ds.StudyInstanceUID for ds in study}) == 1


def test_patient_matches_the_gateway_sample():
    text = SAMPLE.read_bytes().decode().replace("\r\n", "\r").replace("\n", "\r")
    pid = next(s for s in text.split("\r") if s.startswith("PID|")).split("|")
    id_, _, _, issuer, _ = pid[3].split("^")
    ds = build_study(by_accession("ACC7001"))[0]
    assert ds.PatientID == id_
    assert ds.IssuerOfPatientID == issuer
    assert str(ds.PatientName) == pid[5]
    assert ds.PatientBirthDate == pid[7]
    assert ds.PatientSex == pid[8]


def test_instances_round_trip_through_part10():
    for ds in build_study(by_accession("ACC7002")):
        back = pydicom.dcmread(io.BytesIO(to_bytes(ds)))
        assert back.SOPInstanceUID == ds.SOPInstanceUID
        assert len(back.PixelData) == back.Rows * back.Columns * 2


def test_every_instance_is_marked_synthetic():
    for order in ORDERS:
        for ds in build_study(order):
            assert ds.ImageComments.startswith("Synthetic")
            assert str(ds.PatientName).startswith("TESTPATIENT")
