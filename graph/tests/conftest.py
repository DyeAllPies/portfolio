import json
import os
from pathlib import Path

import httpx
import pytest
from neo4j import GraphDatabase

from labgraph.project import ensure_schema

FIXTURES = Path(__file__).parent / "fixtures"


def load(name: str) -> dict:
    return json.loads((FIXTURES / name).read_text())


@pytest.fixture
def driver():
    drv = GraphDatabase.driver(
        os.environ.get("NEO4J_URI", "bolt://localhost:7687"),
        auth=(os.environ.get("NEO4J_USER", "neo4j"), os.environ.get("NEO4J_PASSWORD", "labgraph-demo")),
    )
    with drv.session() as s:
        s.run("MATCH (n) DETACH DELETE n").consume()
    ensure_schema(drv)
    yield drv
    drv.close()


def gateway(patients: dict | None = None, observations: dict | None = None) -> httpx.Client:
    """A client over a mock transport serving the two fixture bundles (or the ones given)."""
    bodies = {
        "/fhir/Patient": patients or load("patients.json"),
        "/fhir/Observation": observations or load("observations.json"),
    }

    def handler(request: httpx.Request) -> httpx.Response:
        if request.url.path in bodies:
            return httpx.Response(200, json=bodies[request.url.path])
        return httpx.Response(404)

    return httpx.Client(base_url="http://gateway.test", transport=httpx.MockTransport(handler))


@pytest.fixture
def http():
    return gateway()
