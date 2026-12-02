import httpx
import pytest

from synthimaging.generate import ORDERS
from synthimaging.seed import seed


def make_client(orm_status=200):
    log = []

    def handler(request):
        path = request.url.path
        log.append((request.method, path, request.url.params.get("AccessionNumber")))
        if request.method == "POST" and path == "/dicom-web/studies":
            return httpx.Response(200, json={"00081199": {"vr": "SQ", "Value": [{}]}})
        if request.method == "GET" and path == "/dicom-web/studies":
            acc = request.url.params.get("AccessionNumber")
            if acc is None:
                return httpx.Response(204)
            return httpx.Response(200, json=[{"0020000D": {"vr": "UI", "Value": ["1.2." + acc[3:]]}}])
        if path == "/health":
            return httpx.Response(200, text="ok")
        if request.method == "POST" and path == "/hl7/orm":
            return httpx.Response(orm_status, text="x")
        return httpx.Response(404)

    return httpx.Client(transport=httpx.MockTransport(handler)), log


def test_seed_stows_before_it_posts_the_order():
    client, log = make_client()
    done = seed("http://orthanc", "http://gw", wait=1, client=client)
    assert [d[0] for d in done] == [o.accession for o in ORDERS]
    assert [d[2] for d in done] == [2, 3, 3]
    stows = [i for i, c in enumerate(log) if c[:2] == ("POST", "/dicom-web/studies")]
    orms = [i for i, c in enumerate(log) if c[:2] == ("POST", "/hl7/orm")]
    assert len(stows) == len(orms) == len(ORDERS)
    for s, o in zip(stows, orms):
        assert s < o
    assert orms[0] < stows[1]


def test_seed_without_gateway_posts_no_order():
    client, log = make_client()
    seed("http://orthanc", wait=1, client=client)
    assert not any(c[1] == "/hl7/orm" for c in log)


def test_seed_fails_when_the_gateway_rejects_the_order():
    client, _ = make_client(orm_status=422)
    with pytest.raises(RuntimeError):
        seed("http://orthanc", "http://gw", wait=1, client=client)
