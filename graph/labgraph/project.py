"""Reads the gateway's FHIR API and writes patients, orders, results and analytes to Neo4j."""

from __future__ import annotations

import time

import httpx
from neo4j.exceptions import ServiceUnavailable

LOINC = "http://loinc.org"


def _first(items):
    return (items or [{}])[0]


def _ref(reference):
    return (reference or {}).get("reference", "").split("/")[-1] or None


def ensure_schema(driver) -> None:
    with driver.session() as session:
        for label in ("Patient", "Order", "Observation", "Analyte"):
            session.run(
                f"CREATE CONSTRAINT {label.lower()}_id IF NOT EXISTS "
                f"FOR (x:{label}) REQUIRE x.id IS UNIQUE"
            ).consume()


def fetch(http: httpx.Client) -> tuple[list[dict], list[dict]]:
    """The gateway's Patient and Observation resources (an unfiltered search returns every one)."""
    out = []
    for path in ("/fhir/Patient", "/fhir/Observation"):
        try:
            res = http.get(path)
        except httpx.HTTPError as e:
            raise RuntimeError(f"The gateway is not reachable ({type(e).__name__}).") from e
        res.raise_for_status()
        out.append([e["resource"] for e in res.json().get("entry", [])])
    return out[0], out[1]


def patient_props(p: dict) -> dict:
    name = _first(p.get("name"))
    return {
        "name": " ".join([*name.get("given", []), name.get("family", "")]).strip(),
        "mrn": _first(p.get("identifier")).get("value"),
        "birth_date": p.get("birthDate"),
        "gender": p.get("gender"),
    }


def observation_row(o: dict) -> dict | None:
    """One row for the graph, or None where the Observation has no LOINC coding."""
    coding = next((c for c in o.get("code", {}).get("coding", []) if c.get("system") == LOINC), None)
    if coding is None or not coding.get("code"):
        return None
    flag = _first(_first(o.get("interpretation")).get("coding")).get("code")
    q = o.get("valueQuantity") or {}
    return {
        "id": o["id"],
        "patient": _ref(o.get("subject")),
        "order": _ref(o.get("specimen")),
        "loinc": coding["code"],
        "analyte_name": coding.get("display"),
        "props": {
            "value": q.get("value"),
            "unit": q.get("unit"),
            "value_text": o.get("valueString"),
            "flag": flag,
            "abnormal": flag is not None and flag != "N",
            "status": o.get("status"),
            "effective": o.get("effectiveDateTime"),
        },
    }


def _write_patients(tx, rows):
    tx.run(
        "UNWIND $rows AS row "
        "MERGE (p:Patient {id: row.id}) "
        "SET p += row.props",
        rows=rows,
    )


def _write_observations(tx, rows):
    tx.run(
        "UNWIND $rows AS row "
        "MERGE (o:Observation {id: row.id}) "
        "SET o += row.props",
        rows=rows,
    )
    tx.run(
        "UNWIND $rows AS row "
        "MATCH (o:Observation {id: row.id}) "
        "MERGE (a:Analyte {id: row.loinc}) "
        "SET a.name = row.analyte_name "
        "MERGE (o)-[:OF_ANALYTE]->(a)",
        rows=rows,
    )
    tx.run(
        "UNWIND $rows AS row "
        "MATCH (o:Observation {id: row.id}) "
        "MERGE (p:Patient {id: row.patient}) "
        "MERGE (p)-[:HAS_RESULT]->(o)",
        rows=[r for r in rows if r["patient"]],
    )
    tx.run(
        "UNWIND $rows AS row "
        "MATCH (o:Observation {id: row.id}) "
        "MERGE (d:Order {id: row.order}) "
        "MERGE (d)-[:CONTAINS]->(o)",
        rows=[r for r in rows if r["order"]],
    )
    tx.run(
        "UNWIND $rows AS row "
        "MATCH (p:Patient {id: row.patient}) "
        "MATCH (d:Order {id: row.order}) "
        "MERGE (p)-[:HAS_ORDER]->(d)",
        rows=[r for r in rows if r["order"] and r["patient"]],
    )


def project_once(http: httpx.Client, driver) -> dict:
    patients, observations = fetch(http)
    prows = [{"id": p["id"], "props": patient_props(p)} for p in patients]
    parsed = [observation_row(o) for o in observations]
    orows = [r for r in parsed if r is not None]
    with driver.session() as session:
        session.execute_write(_write_patients, prows)
        session.execute_write(_write_observations, orows)
    return {"patients": len(prows), "observations": len(orows), "skipped": len(parsed) - len(orows)}


def watch(http: httpx.Client, driver, seconds: float) -> None:
    while True:
        try:
            print(project_once(http, driver), flush=True)
        except (RuntimeError, ServiceUnavailable) as e:
            print(e, flush=True)
        time.sleep(seconds)
