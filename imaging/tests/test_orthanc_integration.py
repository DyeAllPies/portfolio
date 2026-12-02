import io
import os
import time

import httpx
import pydicom
import pytest

from synthimaging import dicomweb
from synthimaging.generate import ORDERS, build_study
from synthimaging.seed import seed

ORTHANC_URL = os.environ.get("ORTHANC_URL")

STUDY_TAGS = ["0020000D", "00100020", "00080050", "00080020", "00080030", "00081030",
              "00080061", "00201206", "00201208"]


@pytest.mark.skipif(not ORTHANC_URL, reason="ORTHANC_URL not set")
def test_orthanc_round_trip():
    order = ORDERS[0]
    root = ORTHANC_URL.rstrip("/") + "/dicom-web"
    with httpx.Client(timeout=30) as client:
        deadline = time.monotonic() + 60
        while True:
            try:
                if client.get(f"{root}/studies?limit=1").status_code in (200, 204):
                    break
            except httpx.TransportError:
                pass
            assert time.monotonic() < deadline, "Orthanc not ready after 60 s"
            time.sleep(1)

        seed(ORTHANC_URL, orders=[order], wait=60, client=client)
        studies = dicomweb.qido_studies(client, root, PatientID="SYN000123")
        mine = [s for s in studies if dicomweb.tag(s, "00080050") == order.accession]
        assert len(mine) == 1
        for key in STUDY_TAGS:
            assert dicomweb.tag(mine[0], key) is not None, f"QIDO-RS study answer lacks {key}"

        study_uid = dicomweb.tag(mine[0], "0020000D")
        series = dicomweb.qido_series(client, root, study_uid)
        assert len(series) == 2
        for s in series:
            assert dicomweb.tag(s, "0020000E")
            assert dicomweb.tag(s, "00080060")

        generated = build_study(order)[0]
        raw = dicomweb.wado_instance(client, root, generated.StudyInstanceUID,
                                     generated.SeriesInstanceUID, generated.SOPInstanceUID)
        assert pydicom.dcmread(io.BytesIO(raw)).SOPInstanceUID == generated.SOPInstanceUID
