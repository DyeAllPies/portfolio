"""HL7 v2 ORM^O01 orders that carry the accession number of a DICOM study."""
from datetime import datetime, timezone

from .generate import Order


def _ts(d: datetime) -> str:
    return d.astimezone(timezone.utc).strftime("%Y%m%d%H%M%S") + "+0000"


def orm_o01(order: Order, control_id: str, now: datetime) -> str:
    family, given = order.name.split("^")
    n = order.accession[3:]
    t = _ts(order.when)
    segments = [
        f"MSH|^~\\&|SYNTHRIS|SYNTH-HOSP|LABGATEWAY|DEMO|{_ts(now)}||ORM^O01^ORM_O01|{control_id}|P|2.5.1",
        f"PID|1||{order.patient_id}^^^{order.issuer}^MR||{family}^{given}||{order.birth_date}|{order.sex}",
        f"ORC|NW|PLC{n}|{order.accession}||SC||||{t}",
        # OBR-6 requested date/time, OBR-24 diagnostic service section (the modality)
        f"OBR|1|PLC{n}|{order.accession}|{order.loinc}^{order.procedure}^LN||{t}" + "|" * 18 + order.modality,
    ]
    return "\r".join(segments) + "\r"
