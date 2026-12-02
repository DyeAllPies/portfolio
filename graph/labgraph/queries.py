"""Read-only Cypher over the projected graph."""

from __future__ import annotations


def _shared_abnormal(tx):
    result = tx.run(
        "MATCH (p:Patient)-[:HAS_RESULT]->(o:Observation {abnormal: true})-[:OF_ANALYTE]->(a:Analyte) "
        "WITH a, collect(DISTINCT p.id) AS unsorted "
        "WHERE size(unsorted) >= 2 "
        "UNWIND unsorted AS pid "
        "WITH a, pid ORDER BY pid "
        "WITH a, collect(pid) AS ids "
        "RETURN a.id AS loinc, a.name AS name, size(ids) AS patients, ids AS patient_ids "
        "ORDER BY patients DESC, loinc ASC"
    )
    return [r.data() for r in result]


def shared_abnormal(driver) -> list[dict]:
    """Analytes at least two distinct patients have an abnormal result of."""
    with driver.session() as session:
        return session.execute_read(_shared_abnormal)


def _trend(tx, patient_id, loinc):
    result = tx.run(
        "MATCH (:Patient {id: $patient_id})-[:HAS_RESULT]->(o:Observation)-[:OF_ANALYTE]->(:Analyte {id: $loinc}) "
        "RETURN o.effective AS time, o.value AS value, o.unit AS unit, o.flag AS flag "
        "ORDER BY datetime(o.effective) ASC",
        patient_id=patient_id,
        loinc=loinc,
    )
    return [r.data() for r in result]


def trend(driver, patient_id: str, loinc: str) -> list[dict]:
    """One patient's results of one analyte, oldest first."""
    with driver.session() as session:
        return session.execute_read(_trend, patient_id, loinc)
