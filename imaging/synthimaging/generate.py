"""Synthetic DICOM studies. All data is synthetic: no real image, no real header.

Tags the gateway reads from QIDO-RS:

Study level: 0020000D StudyInstanceUID, 00100020 PatientID, 00080050 AccessionNumber,
00080020 StudyDate, 00080030 StudyTime, 00081030 StudyDescription,
00080061 ModalitiesInStudy, 00201206 NumberOfStudyRelatedSeries,
00201208 NumberOfStudyRelatedInstances; optional 00100021 IssuerOfPatientID.

Series level: 0020000E SeriesInstanceUID, 00080060 Modality, 00200011 SeriesNumber,
0008103E SeriesDescription, 00201209 NumberOfSeriesRelatedInstances.
"""
import io
import struct
import uuid
from dataclasses import dataclass
from datetime import datetime, timezone

from pydicom.dataset import Dataset, FileMetaDataset
from pydicom.uid import ExplicitVRLittleEndian, UID

NAMESPACE = uuid.uuid5(uuid.NAMESPACE_DNS, "synthimaging.invalid")
SOP_CLASS = {"CR": "1.2.840.10008.5.1.4.1.1.1", "CT": "1.2.840.10008.5.1.4.1.1.2"}
SIZE = 64


@dataclass(frozen=True)
class Order:
    accession: str
    patient_id: str
    issuer: str
    name: str
    birth_date: str
    sex: str
    modality: str
    loinc: str
    procedure: str
    when: datetime


_WHEN = datetime(2026, 11, 30, 10, 0, 0, tzinfo=timezone.utc)
ORDERS = [
    Order("ACC7001", "SYN000123", "SYNTHMRN", "TESTPATIENT^ALPHA", "19850412", "F",
          "CR", "36643-5", "XR Chest 2 Views", _WHEN),
    Order("ACC7002", "SYN000123", "SYNTHMRN", "TESTPATIENT^ALPHA", "19850412", "F",
          "CT", "30799-1", "CT Head WO contrast", _WHEN.replace(hour=11)),
    Order("ACC7003", "SYN000007", "SYNTHMRN", "TESTPATIENT^HOTEL", "19570101", "F",
          "CT", "30799-1", "CT Head WO contrast", _WHEN.replace(hour=12)),
]


def uid(key: str) -> str:
    return "2.25." + str(uuid.uuid5(NAMESPACE, key).int)


def pixels(seed: int) -> bytes:
    """64x64 16-bit pattern: a gradient plus a disc whose centre depends on `seed`."""
    cx, cy = 20 + (seed * 7) % 24, 20 + (seed * 11) % 24
    out = bytearray()
    for y in range(SIZE):
        for x in range(SIZE):
            v = (x + y) * 16
            if (x - cx) ** 2 + (y - cy) ** 2 <= 100:
                v = 3000
            out += struct.pack("<H", min(v, 4095))
    return bytes(out)


def _series_plan(order: Order) -> list[tuple[str, int]]:
    if order.modality == "CR":
        return [("PA", 1), ("LAT", 1)]
    return [("Head axial", 3)]


def build_study(order: Order) -> list[Dataset]:
    study_uid = uid(f"study/{order.accession}")
    instances = []
    for n, (desc, count) in enumerate(_series_plan(order), 1):
        series_uid = uid(f"series/{order.accession}/{n}")
        for i in range(1, count + 1):
            sop_uid = uid(f"sop/{order.accession}/{n}/{i}")
            ds = Dataset()
            ds.file_meta = FileMetaDataset()
            ds.file_meta.MediaStorageSOPClassUID = UID(SOP_CLASS[order.modality])
            ds.file_meta.MediaStorageSOPInstanceUID = UID(sop_uid)
            ds.file_meta.TransferSyntaxUID = ExplicitVRLittleEndian
            ds.file_meta.ImplementationClassUID = UID("2.25.1")
            ds.SOPClassUID = SOP_CLASS[order.modality]
            ds.SOPInstanceUID = sop_uid
            ds.PatientID = order.patient_id
            ds.IssuerOfPatientID = order.issuer
            ds.PatientName = order.name
            ds.PatientBirthDate = order.birth_date
            ds.PatientSex = order.sex
            ds.StudyInstanceUID = study_uid
            ds.StudyDate = order.when.strftime("%Y%m%d")
            ds.StudyTime = order.when.strftime("%H%M%S")
            ds.TimezoneOffsetFromUTC = "+0000"
            ds.AccessionNumber = order.accession
            ds.StudyDescription = order.procedure
            ds.Modality = order.modality
            ds.SeriesInstanceUID = series_uid
            ds.SeriesNumber = n
            ds.SeriesDescription = desc
            ds.InstanceNumber = i
            ds.Manufacturer = "SYNTHETIC"
            ds.InstitutionName = "SYNTH-HOSP"
            ds.ImageComments = "Synthetic image. No real patient data."
            ds.BurnedInAnnotation = "NO"
            ds.SamplesPerPixel = 1
            ds.PhotometricInterpretation = "MONOCHROME2"
            ds.Rows = SIZE
            ds.Columns = SIZE
            ds.BitsAllocated = 16
            ds.BitsStored = 12
            ds.HighBit = 11
            ds.PixelRepresentation = 0
            ds.PixelData = pixels(n * 10 + i)
            instances.append(ds)
    return instances


def to_bytes(ds: Dataset) -> bytes:
    buf = io.BytesIO()
    ds.save_as(buf, enforce_file_format=True)
    return buf.getvalue()
