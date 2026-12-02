"""Seed Orthanc with the synthetic studies and, optionally, post the matching orders."""
import time
from datetime import datetime, timezone

import httpx

from . import dicomweb
from .generate import ORDERS, build_study
from .orders import orm_o01


def _wait(client: httpx.Client, url: str, ok: tuple, wait: float, what: str) -> None:
    deadline = time.monotonic() + wait
    while True:
        try:
            if client.get(url).status_code in ok:
                return
        except httpx.TransportError:
            pass
        if time.monotonic() >= deadline:
            raise RuntimeError(f"{what} not ready at {url} after {wait:g}s")
        time.sleep(1)


def seed(orthanc_url, gateway_url=None, orders=ORDERS, wait=60.0, client=None) -> list[tuple[str, str, int]]:
    own = client is None
    client = client or httpx.Client(timeout=30)
    try:
        root = orthanc_url.rstrip("/") + "/dicom-web"
        _wait(client, f"{root}/studies?limit=1", (200, 204), wait, "Orthanc")
        done = []
        for order in orders:
            instances = build_study(order)
            dicomweb.stow(client, root, instances)
            found = dicomweb.qido_studies(client, root, AccessionNumber=order.accession)
            if not found:
                raise RuntimeError(f"study {order.accession} not found in Orthanc after STOW-RS")
            done.append((order.accession, dicomweb.tag(found[0], "0020000D"), len(instances)))
            if gateway_url:
                gw = gateway_url.rstrip("/")
                _wait(client, f"{gw}/health", (200,), wait, "gateway")
                msg = orm_o01(order, f"ORM{order.accession[3:]}", datetime.now(timezone.utc))
                r = client.post(f"{gw}/hl7/orm", content=msg.encode(),
                                headers={"Content-Type": "x-application/hl7-v2+er7"})
                if r.status_code != 200:
                    raise RuntimeError(f"gateway rejected order {order.accession}: {r.status_code} {r.text[:200]}")
        return done
    finally:
        if own:
            client.close()
