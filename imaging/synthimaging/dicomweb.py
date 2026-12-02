"""Minimal DICOMweb client (STOW-RS, QIDO-RS, WADO-RS) over httpx."""
import json

import httpx

from .generate import to_bytes

JSON = "application/dicom+json"


class StowError(Exception):
    pass


def multipart_related(parts: list[bytes], boundary: str) -> tuple[str, bytes]:
    body = b""
    for part in parts:
        body += f"--{boundary}\r\nContent-Type: application/dicom\r\n\r\n".encode() + part + b"\r\n"
    body += f"--{boundary}--\r\n".encode()
    return f'multipart/related; type="application/dicom"; boundary={boundary}', body


def tag(item: dict, key: str):
    values = item.get(key, {}).get("Value")
    return values[0] if values else None


def stow(client: httpx.Client, root: str, instances) -> dict:
    ctype, body = multipart_related([to_bytes(ds) for ds in instances], "synthimaging-boundary")
    r = client.post(f"{root}/studies", content=body, headers={"Content-Type": ctype, "Accept": JSON})
    if not 200 <= r.status_code < 300:
        raise StowError(f"STOW-RS answered {r.status_code}: {r.text[:200]}")
    answer = r.json() if r.content.strip() else {}
    if answer.get("00081198", {}).get("Value"):
        raise StowError(f"STOW-RS reported failed instances: {answer['00081198']['Value']}")
    return answer


def _get_list(client: httpx.Client, url: str, params=None) -> list:
    r = client.get(url, params=params, headers={"Accept": JSON})
    if r.status_code == 204 or (r.status_code == 200 and not r.content.strip()):
        return []
    if r.status_code != 200:
        raise httpx.HTTPStatusError(f"QIDO-RS answered {r.status_code}", request=r.request, response=r)
    return json.loads(r.content)


def qido_studies(client: httpx.Client, root: str, **params) -> list:
    # Orthanc leaves StudyDescription out of the study answer unless it is asked for.
    query = [(key, value) for key, value in params.items()] + [("includefield", "00081030")]
    return _get_list(client, f"{root}/studies", query)


def qido_series(client: httpx.Client, root: str, study_uid: str) -> list:
    return _get_list(client, f"{root}/studies/{study_uid}/series")


def wado_instance(client: httpx.Client, root: str, study: str, series: str, instance: str) -> bytes:
    r = client.get(f"{root}/studies/{study}/series/{series}/instances/{instance}",
                   headers={"Accept": 'multipart/related; type="application/dicom"'})
    r.raise_for_status()
    boundary = None
    for piece in r.headers["content-type"].split(";"):
        piece = piece.strip()
        if piece.lower().startswith("boundary="):
            boundary = piece[len("boundary="):].strip('"')
    if not boundary:
        raise ValueError("WADO-RS response has no multipart boundary")
    delim = f"--{boundary}".encode()
    start = r.content.index(delim)
    head_end = r.content.index(b"\r\n\r\n", start) + 4
    end = r.content.index(b"\r\n" + delim, head_end)
    return r.content[head_end:end]
