from pathlib import Path

import json

import httpx
from mcp.shared.memory import create_connected_server_and_client_session

from labmcp.server import build_server

FIX = Path(__file__).parent / "fixtures"
PID = "pat-SYNTHMRN-SYN000123"


def gateway(request: httpx.Request) -> httpx.Response:
    p = request.url.path
    if p == "/fhir/Patient":
        return httpx.Response(200, content=(FIX / "patients.json").read_bytes())
    if p == f"/fhir/Patient/{PID}":
        return httpx.Response(200, content=(FIX / "patient.json").read_bytes())
    if p == "/fhir/Observation" and request.url.params.get("patient") == PID:
        return httpx.Response(200, content=(FIX / "observations.json").read_bytes())
    if p.startswith("/fhir/Patient/"):
        return httpx.Response(404, json={"resourceType": "OperationOutcome"})
    return httpx.Response(500)


async def call(name, args, handler=gateway):
    client = httpx.AsyncClient(transport=httpx.MockTransport(handler), base_url="http://gw")
    async with create_connected_server_and_client_session(build_server(client)._mcp_server) as s:
        if name == "__list__":
            return await s.list_tools()
        return await s.call_tool(name, args)


async def test_lists_the_three_tools():
    tools = {t.name: t for t in (await call("__list__", None)).tools}
    assert set(tools) == {"search_patients", "get_results", "explain_flag"}
    assert tools["get_results"].inputSchema["required"] == ["patient_id"]


async def test_search_patients_filters_by_name_mrn_or_id():
    all_ = (await call("search_patients", {})).structuredContent["result"]
    assert [p["id"] for p in all_] == [PID] and all_[0]["name"] == "ALPHA TESTPATIENT" and all_[0]["mrn"] == "SYN000123"
    assert (await call("search_patients", {"query": "syn000"})).structuredContent["result"]
    assert (await call("search_patients", {"query": "zzz"})).structuredContent["result"] == []


async def test_search_ignores_gender_birth_date_and_a_missing_mrn():
    assert (await call("search_patients", {"query": "female"})).structuredContent["result"] == []
    bundle = json.loads((FIX / "patients.json").read_text())
    patient = bundle["entry"][0]["resource"]
    patient.pop("identifier", None)

    async def hits(q):
        r = await call("search_patients", {"query": q}, lambda request: httpx.Response(200, json=bundle))
        return r.structuredContent["result"]

    assert await hits("none") == []
    assert await hits(patient["birthDate"][:4]) == []
    assert await hits("alpha")


async def test_get_results_returns_each_observation_with_source_and_summary():
    r = await call("get_results", {"patient_id": f"Patient/{PID}"})
    rows = r.structuredContent["result"]
    assert rows[0]["source"] == "Observation/MSG00001-1-1" and len(rows) == 4
    hgb = rows[0]
    assert (hgb["value"], hgb["unit"], hgb["flag"], hgb["reference_range"]) == (10.9, "g/dL", "L", "12.0-15.5")
    assert "Flag: L (Low)." in hgb["summary"] and "Value: 10.9 g/dL." in hgb["summary"]


async def test_unknown_patient_is_a_tool_error():
    r = await call("get_results", {"patient_id": "pat-nope"})
    assert r.isError and "No patient with id pat-nope" in r.content[0].text


async def test_gateway_down_is_a_tool_error():
    def down(request):
        raise httpx.ConnectError("refused")
    r = await call("search_patients", {}, down)
    assert r.isError and "not reachable" in r.content[0].text


async def test_explain_flag():
    ok = await call("explain_flag", {"code": "ll"})
    assert ok.structuredContent == {"code": "LL", "display": "Critical low", "meaning": "The result is far below the reference range."}
    bad = await call("explain_flag", {"code": "ZZ"})
    assert bad.isError and "Unknown flag" in bad.content[0].text


async def test_patient_id_is_quoted_into_the_path():
    seen = []

    def spy(request):
        seen.append(request.url.raw_path.decode())
        return httpx.Response(404, json={"resourceType": "OperationOutcome"})

    for bad in ("x?y=1", "../x"):
        assert (await call("get_results", {"patient_id": bad}, spy)).isError
    assert seen == ["/fhir/Patient/x%3Fy%3D1", "/fhir/Patient/..%2Fx"]


async def test_gateway_error_on_the_patient_lookup_is_a_tool_error():
    seen = []

    def broken(request):
        seen.append(request.url.path)
        return httpx.Response(500)

    r = await call("get_results", {"patient_id": PID}, broken)
    assert r.isError and seen == [f"/fhir/Patient/{PID}"]
