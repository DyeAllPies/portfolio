import copy

import httpx
import pytest

from conftest import gateway, load
from labgraph.project import fetch, project_once

B = "pat-SYNTHMRN-SYN000456"


def count(driver, cypher: str) -> int:
    with driver.session() as s:
        return s.run(cypher).single()[0]


def counts(driver) -> dict:
    out = {}
    for label in ("Patient", "Order", "Observation", "Analyte"):
        out[label] = count(driver, f"MATCH (n:{label}) RETURN count(n)")
    for rel in ("HAS_ORDER", "CONTAINS", "HAS_RESULT", "OF_ANALYTE"):
        out[rel] = count(driver, f"MATCH ()-[r:{rel}]->() RETURN count(r)")
    return out


EXPECTED = {
    "Patient": 2, "Order": 4, "Observation": 8, "Analyte": 4,
    "HAS_ORDER": 4, "CONTAINS": 7, "HAS_RESULT": 8, "OF_ANALYTE": 8,
}


def test_projection_counts(driver, http):
    summary = project_once(http, driver)
    assert summary == {"patients": 2, "observations": 8, "skipped": 0}
    assert counts(driver) == EXPECTED
    with driver.session() as s:
        orders = [r[0] for r in s.run("MATCH (o:Order) RETURN o.id AS id ORDER BY id")]
    assert orders == ["MSG00001-spm1", "MSG00001-spm2", "MSG00002-spm1", "MSG00003-spm1"]


def test_replay_is_idempotent(driver, http):
    project_once(http, driver)
    project_once(http, driver)
    assert counts(driver) == EXPECTED


def test_corrected_result_updates_in_place(driver, http):
    project_once(http, driver)
    obs = copy.deepcopy(load("observations.json"))
    r = next(e["resource"] for e in obs["entry"] if e["resource"]["id"] == "MSG00001-1-1")
    r["valueQuantity"]["value"] = 12.4
    r["interpretation"][0]["coding"][0]["code"] = "N"
    project_once(gateway(observations=obs), driver)
    assert counts(driver)["Observation"] == 8
    with driver.session() as s:
        o = s.run("MATCH (o:Observation {id: 'MSG00001-1-1'}) RETURN o").single()[0]
    assert (o["value"], o["flag"], o["abnormal"]) == (12.4, "N", False)


def test_observation_without_order_keeps_has_result(driver, http):
    project_once(http, driver)
    has_result = (
        "MATCH (:Patient {id: $pid})-[:HAS_RESULT]->(:Observation {id: 'MSG00004-1-1'}) RETURN count(*)"
    )
    with driver.session() as s:
        assert s.run(has_result, pid=B).single()[0] == 1
    assert count(driver, "MATCH (:Order)-[:CONTAINS]->(:Observation {id: 'MSG00004-1-1'}) RETURN count(*)") == 0


def test_observation_without_loinc_is_skipped_and_counted(driver):
    obs = copy.deepcopy(load("observations.json"))
    r = next(e["resource"] for e in obs["entry"] if e["resource"]["id"] == "MSG00001-1-2")
    r["code"]["coding"][0]["system"] = "http://example.org/local-codes"
    summary = project_once(gateway(observations=obs), driver)
    assert summary == {"patients": 2, "observations": 7, "skipped": 1}
    assert count(driver, "MATCH (o:Observation {id: 'MSG00001-1-2'}) RETURN count(o)") == 0
    assert count(driver, "MATCH (a:Analyte {id: '6690-2'}) RETURN count(a)") == 0


def test_gateway_down_is_an_error():
    def boom(request):
        raise httpx.ConnectError("refused")

    client = httpx.Client(base_url="http://gateway.test", transport=httpx.MockTransport(boom))
    with pytest.raises(RuntimeError, match="not reachable"):
        fetch(client)
