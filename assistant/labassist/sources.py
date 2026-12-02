"""Turn the gateway's FHIR resources and the reference notes into documents.

Every document carries a stable ``source`` id in its metadata, which is what
the assistant cites: ``Observation/<id>`` for a result and
``lab-reference.md#<section>`` for a section of the notes.
"""

from __future__ import annotations

import json
import re
from pathlib import Path

import httpx
from langchain_core.documents import Document


def observation_text(obs: dict) -> str:
    """One readable sentence block per Observation, built only from its fields."""
    coding = (obs.get("code", {}).get("coding") or [{}])[0]
    name = coding.get("display") or obs.get("code", {}).get("text") or "Unknown test"
    parts = [f"Lab result: {name} (LOINC {coding.get('code', '?')})."]

    if "valueQuantity" in obs:
        q = obs["valueQuantity"]
        parts.append(f"Value: {q.get('value')} {q.get('unit', '')}".rstrip() + ".")
    elif "valueString" in obs:
        parts.append(f"Value: {obs['valueString']}.")
    elif "valueCodeableConcept" in obs:
        c = (obs["valueCodeableConcept"].get("coding") or [{}])[0]
        parts.append(f"Value: {c.get('display') or c.get('code')}.")

    rr = (obs.get("referenceRange") or [{}])[0]
    if rr.get("text"):
        parts.append(f"Reference range: {rr['text']}.")

    interp = (obs.get("interpretation") or [{}])[0].get("coding") or [{}]
    if interp[0].get("code"):
        parts.append(f"Flag: {interp[0]['code']} ({interp[0].get('display', '')}).")

    if obs.get("status"):
        parts.append(f"Status: {obs['status']}.")
    if obs.get("effectiveDateTime"):
        parts.append(f"Time: {obs['effectiveDateTime']}.")
    if obs.get("subject", {}).get("reference"):
        parts.append(f"Patient: {obs['subject']['reference']}.")
    return " ".join(parts)


def observations_from_bundle(bundle: dict) -> list[Document]:
    docs = []
    for entry in bundle.get("entry", []):
        res = entry.get("resource", {})
        if res.get("resourceType") != "Observation":
            continue
        docs.append(Document(
            page_content=observation_text(res),
            metadata={"source": f"Observation/{res['id']}", "kind": "result"},
        ))
    return docs


def load_observations(path: Path | None = None, gateway: str | None = None,
                      patient: str | None = None) -> list[Document]:
    """From a saved searchset Bundle, or live from the gateway's FHIR search."""
    if gateway:
        params = {"patient": patient} if patient else {}
        bundle = httpx.get(f"{gateway.rstrip('/')}/fhir/Observation", params=params, timeout=10).raise_for_status().json()
    else:
        bundle = json.loads(Path(path).read_text(encoding="utf-8"))
    return observations_from_bundle(bundle)


def reference_sections(path: Path) -> list[Document]:
    """One document per '## ' section of the notes."""
    text = Path(path).read_text(encoding="utf-8")
    docs = []
    for block in re.split(r"(?m)^## ", text)[1:]:
        title, _, body = block.partition("\n")
        slug = re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-")
        docs.append(Document(
            page_content=f"{title.strip()}. {' '.join(body.split())}",
            metadata={"source": f"{Path(path).name}#{slug}", "kind": "reference"},
        ))
    return docs
