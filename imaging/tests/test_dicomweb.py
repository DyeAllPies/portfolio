import httpx
import pytest

from synthimaging import dicomweb
from synthimaging.generate import ORDERS, build_study

ROOT = "http://orthanc/dicom-web"


def client_for(handler):
    return httpx.Client(transport=httpx.MockTransport(handler))


def test_multipart_framing():
    ctype, body = dicomweb.multipart_related([b"AAA", b"BBB"], "bnd")
    assert 'type="application/dicom"' in ctype
    assert "boundary=bnd" in ctype
    assert body.startswith(b"--bnd\r\nContent-Type: application/dicom\r\n\r\n")
    assert body.endswith(b"\r\n--bnd--\r\n")
    assert body.count(b"--bnd\r\n") == 2

    seen = {}

    def handler(request):
        seen["ctype"] = request.headers["content-type"]
        seen["body"] = request.content
        return httpx.Response(200, json={"00081199": {"vr": "SQ", "Value": [{}]}})

    dicomweb.stow(client_for(handler), ROOT, build_study(ORDERS[0]))
    assert 'type="application/dicom"' in seen["ctype"]
    assert seen["body"].startswith(b"--synthimaging-boundary\r\nContent-Type: application/dicom\r\n\r\n")


def test_stow_raises_on_failed_sequence():
    failed = {"00081198": {"vr": "SQ", "Value": [{"00081197": {"vr": "US", "Value": [272]}}]}}
    client = client_for(lambda r: httpx.Response(200, json=failed))
    with pytest.raises(dicomweb.StowError):
        dicomweb.stow(client, ROOT, build_study(ORDERS[0]))
    client = client_for(lambda r: httpx.Response(409, text="conflict"))
    with pytest.raises(dicomweb.StowError):
        dicomweb.stow(client, ROOT, build_study(ORDERS[0]))


def test_stow_ok():
    ok = {"00081199": {"vr": "SQ", "Value": [{}, {}]}}
    client = client_for(lambda r: httpx.Response(200, json=ok))
    assert dicomweb.stow(client, ROOT, build_study(ORDERS[0])) == ok


def test_qido_204_is_empty():
    assert dicomweb.qido_studies(client_for(lambda r: httpx.Response(204)), ROOT) == []
    assert dicomweb.qido_series(client_for(lambda r: httpx.Response(204)), ROOT, "1.2") == []
    item = {"0020000D": {"vr": "UI", "Value": ["1.2.3"]}}
    assert dicomweb.qido_studies(client_for(lambda r: httpx.Response(200, json=[item])), ROOT) == [item]
    assert dicomweb.tag(item, "0020000D") == "1.2.3"
    assert dicomweb.tag(item, "00100020") is None
    with pytest.raises(httpx.HTTPStatusError):
        dicomweb.qido_studies(client_for(lambda r: httpx.Response(500)), ROOT)


def test_wado_instance_returns_the_first_part():
    part = b"DICM\r\nbinary\x00\x01\r\n"
    body = (b"--xyz\r\nContent-Type: application/dicom\r\n\r\n" + part + b"\r\n--xyz--\r\n")
    seen = {}

    def handler(request):
        seen["path"] = request.url.path
        seen["accept"] = request.headers["accept"]
        return httpx.Response(200, content=body,
                              headers={"Content-Type": 'multipart/related; type="application/dicom"; boundary=xyz'})

    assert dicomweb.wado_instance(client_for(handler), ROOT, "S", "R", "I") == part
    assert seen["path"] == "/dicom-web/studies/S/series/R/instances/I"
    assert 'type="application/dicom"' in seen["accept"]


def test_qido_studies_asks_for_the_study_description():
    seen = []

    def handler(request):
        seen.append(request.url.params)
        return httpx.Response(204)

    dicomweb.qido_studies(client_for(handler), ROOT, PatientID="SYN000123")
    assert seen[0]["PatientID"] == "SYN000123"
    assert "00081030" in seen[0].get_list("includefield")
