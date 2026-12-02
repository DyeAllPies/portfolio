"""Build the analytics dataset by sending synthetic HL7 messages through the gateway.

  python analytics/generate.py [--gateway http://localhost:8080] [--seed 42]

The script makes ORU^R01 messages for synthetic patients (CBC and glucose
orders over 60 days), posts each one to the gateway's /hl7/oru, then reads the
results back through FHIR search and writes analytics/results.csv. So the
Power BI report reads data that went through the same path a real feed
would. Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import random
import urllib.request
from datetime import datetime, timedelta, timezone
from pathlib import Path

BRT = timezone(timedelta(hours=-3))

# (LOINC, display, UCUM unit, low, high, mean, sd), demo reference ranges
CBC = [
    ("718-7", "Hemoglobin [Mass/volume] in Blood", "g/dL", 12.0, 15.5, 13.6, 1.6),
    ("6690-2", "Leukocytes [#/volume] in Blood by Automated count", "10*3/uL", 4.5, 11.0, 7.4, 2.2),
    ("777-3", "Platelets [#/volume] in Blood by Automated count", "10*3/uL", 150, 450, 290, 80),
]
GLUCOSE = [("2345-7", "Glucose [Mass/volume] in Serum or Plasma", "mg/dL", 70, 99, 96, 18)]
PANELS = [("58410-2", "CBC panel - Blood by Automated count", "Blood", "BLD", CBC),
          ("2345-7", "Glucose [Mass/volume] in Serum or Plasma", "Serum", "SER", GLUCOSE)]
UNITS = ["Outpatient", "Emergency", "Inpatient"]
SURNAMES = ["ALPHA", "BRAVO", "CHARLIE", "DELTA", "ECHO", "FOXTROT", "GOLF", "HOTEL", "INDIA", "JULIET"]


def ts(d: datetime) -> str:
    return d.strftime("%Y%m%d%H%M%S") + d.strftime("%z")


def message(rng: random.Random, n: int, patient: int, collected: datetime, unit: str) -> str:
    code, name, src, spm_code, tests = PANELS[0] if rng.random() < 0.65 else PANELS[1]
    # Emergency samples are processed faster; weekends slower.
    base = {"Emergency": 45, "Inpatient": 120, "Outpatient": 240}[unit]
    tat = rng.gauss(base, base * 0.35) * (1.4 if collected.weekday() >= 5 else 1.0)
    resulted = collected + timedelta(minutes=max(15, tat))
    sex = "F" if patient % 2 else "M"
    lines = [
        f"MSH|^~\\&|SYNTHLAB|{unit.upper()}|LABGATEWAY|DEMO|{ts(resulted)}||ORU^R01^ORU_R01|GEN{n:05d}|P|2.5.1",
        f"PID|1||SYN{patient:06d}^^^SYNTHMRN^MR||TESTPATIENT^{SURNAMES[patient % 10]}||19{50 + patient % 50:02d}0101|{sex}",
        f"OBR|1|ORD{n:05d}|FIL{n:05d}|{code}^{name}^LN|||{ts(collected)}|||||||{src}",
        f"SPM|1|SPEC{n:05d}||{spm_code}^{src}^HL70487|||||||||||||{ts(collected)}",
    ]
    for i, (loinc, disp, ucum, low, high, mean, sd) in enumerate(tests, 1):
        value = round(max(0.1, rng.gauss(mean, sd)), 1)
        flag = "L" if value < low else "H" if value > high else "N"
        lines.append(f"OBX|{i}|NM|{loinc}^{disp}^LN||{value}|{ucum}^{ucum}^UCUM|{low}-{high}|{flag}|||F|||{ts(resulted)}")
    return "\r".join(lines) + "\r"


def post(gateway: str, body: str) -> None:
    req = urllib.request.Request(f"{gateway}/hl7/oru", data=body.encode(), method="POST",
                                 headers={"Content-Type": "x-application/hl7-v2+er7"})
    with urllib.request.urlopen(req, timeout=10) as r:
        r.read()


def search(gateway: str, rtype: str) -> list[dict]:
    with urllib.request.urlopen(f"{gateway}/fhir/{rtype}", timeout=30) as r:
        return [e["resource"] for e in json.load(r).get("entry", [])]


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--gateway", default="http://localhost:8080")
    p.add_argument("--seed", type=int, default=42)
    p.add_argument("--messages", type=int, default=400)
    args = p.parse_args()
    rng = random.Random(args.seed)

    start = datetime(2026, 10, 1, 6, 0, tzinfo=BRT)
    units = {}
    for n in range(1, args.messages + 1):
        collected = start + timedelta(days=rng.randrange(60), minutes=rng.randrange(14 * 60))
        unit = rng.choices(UNITS, weights=[5, 3, 2])[0]
        post(args.gateway, message(rng, n, rng.randrange(1, 81), collected, unit))
        units[f"ORD{n:05d}"] = unit

    specimens = {f"Specimen/{s['id']}": s for s in search(args.gateway, "Specimen")}
    out = Path(__file__).with_name("results.csv")
    with out.open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["observation_id", "patient_id", "order_id", "care_unit", "loinc", "test", "value", "unit",
                    "ref_low", "ref_high", "flag", "status", "collected_at", "resulted_at"])
        for o in search(args.gateway, "Observation"):
            spec = specimens.get(o.get("specimen", {}).get("reference", ""), {})
            order = "ORD" + o["id"].split("-")[0][3:]  # GEN00012-1-1 -> ORD00012
            rr = (o.get("referenceRange") or [{}])[0]
            w.writerow([
                o["id"], o["subject"]["reference"].split("/")[1], order, units.get(order, ""),
                o["code"]["coding"][0]["code"], o["code"]["coding"][0].get("display", ""),
                o["valueQuantity"]["value"], o["valueQuantity"].get("code", ""),
                rr.get("low", {}).get("value", ""), rr.get("high", {}).get("value", ""),
                (o.get("interpretation") or [{"coding": [{"code": ""}]}])[0]["coding"][0]["code"],
                o["status"], spec.get("collection", {}).get("collectedDateTime", ""), o.get("effectiveDateTime", ""),
            ])
    print(f"wrote {out} from {args.messages} messages")


if __name__ == "__main__":
    main()
