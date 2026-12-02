"""Three tools over the gateway's FHIR API: search_patients, get_results, explain_flag."""

from __future__ import annotations

import os
from urllib.parse import quote

import httpx
from mcp.server.fastmcp import FastMCP

DEFAULT_GATEWAY = "http://localhost:8080"

# The v3 ObservationInterpretation codes the gateway emits (OruToFhirMapper.InterpretationText).
FLAGS = {
    "N": ("Normal", "The result is inside the reference range."),
    "L": ("Low", "The result is below the reference range."),
    "H": ("High", "The result is above the reference range."),
    "LL": ("Critical low", "The result is far below the reference range."),
    "HH": ("Critical high", "The result is far above the reference range."),
    "A": ("Abnormal", "The result is outside the expected range of a non-numeric test."),
    "AA": ("Critical abnormal", "The result is critically outside the expected range of a non-numeric test."),
}


def _first(items):
    return (items or [{}])[0]


def patient_row(p: dict) -> dict:
    name = _first(p.get("name"))
    return {
        "id": p["id"],
        "name": " ".join([*name.get("given", []), name.get("family", "")]).strip(),
        "mrn": _first(p.get("identifier")).get("value"),
        "birth_date": p.get("birthDate"),
        "gender": p.get("gender"),
    }


def observation_row(o: dict) -> dict:
    coding = _first(o.get("code", {}).get("coding"))
    name = coding.get("display") or o.get("code", {}).get("text") or "Unknown test"
    interp = _first(o.get("interpretation"))
    flag = _first(interp.get("coding")).get("code")
    q = o.get("valueQuantity") or {}
    value = q.get("value", o.get("valueString"))
    unit = q.get("unit", "")
    rr = _first(o.get("referenceRange")).get("text")
    row = {
        "source": f"Observation/{o['id']}",
        "test": name, "loinc": coding.get("code"),
        "value": value, "unit": unit,
        "reference_range": rr,
        "flag": flag, "flag_text": interp.get("text"),
        "status": o.get("status"), "time": o.get("effectiveDateTime"),
    }
    parts = [f"Lab result: {name} (LOINC {row['loinc'] or '?'})."]
    if value is not None:
        parts.append(f"Value: {value} {unit}".rstrip() + ".")
    if rr:
        parts.append(f"Reference range: {rr}.")
    if flag:
        parts.append(f"Flag: {flag} ({row['flag_text'] or ''}).")
    if row["status"]:
        parts.append(f"Status: {row['status']}.")
    row["summary"] = " ".join(parts)
    return row


def build_server(client: httpx.AsyncClient | None = None, host: str = "127.0.0.1", port: int = 8090) -> FastMCP:
    mcp = FastMCP("lab-gateway", host=host, port=port)
    http = client or httpx.AsyncClient(base_url=os.environ.get("GATEWAY_URL", DEFAULT_GATEWAY), timeout=10)

    async def get(path: str, **params) -> httpx.Response:
        try:
            return await http.get(path, params=params or None)
        except httpx.HTTPError as e:
            raise RuntimeError(f"The gateway is not reachable ({type(e).__name__}).") from e

    @mcp.tool()
    async def search_patients(query: str = "") -> list[dict]:
        """List the patients the gateway holds; query keeps those whose name, MRN or id contains it."""
        res = await get("/fhir/Patient")
        res.raise_for_status()
        rows = [patient_row(e["resource"]) for e in res.json().get("entry", [])]
        q = query.strip().lower()
        return [r for r in rows if not q or q in " ".join([r["name"], r["mrn"] or "", r["id"]]).lower()]

    @mcp.tool()
    async def get_results(patient_id: str) -> list[dict]:
        """A patient's lab results (FHIR Observations), each with a source id and a one-line summary."""
        pid = patient_id.removeprefix("Patient/")
        if pid in ("", ".", ".."):
            raise ValueError(f"No patient with id {pid}.")
        found = await get(f"/fhir/Patient/{quote(pid, safe='')}")
        if found.status_code == 404:
            raise ValueError(f"No patient with id {pid}.")
        found.raise_for_status()
        res = await get("/fhir/Observation", patient=pid)
        res.raise_for_status()
        return [observation_row(e["resource"]) for e in res.json().get("entry", [])]

    @mcp.tool()
    def explain_flag(code: str) -> dict[str, str]:
        """What an interpretation flag code on a result (L, H, LL, HH, N, A, AA) means."""
        key = code.strip().upper()
        if key not in FLAGS:
            raise ValueError(f"Unknown flag {code!r}; the gateway emits {', '.join(FLAGS)}.")
        display, meaning = FLAGS[key]
        return {"code": key, "display": display, "meaning": meaning}

    return mcp
