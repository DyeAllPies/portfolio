from datetime import datetime, timezone

from synthimaging.generate import ORDERS, build_study
from synthimaging.orders import orm_o01

NOW = datetime(2026, 11, 30, 12, 30, 0, tzinfo=timezone.utc)


def parse(msg):
    assert msg.endswith("\r")
    return {s.split("|")[0]: s.split("|") for s in msg.split("\r") if s}


def test_orm_links_order_and_study():
    for order in ORDERS:
        msg = orm_o01(order, "CTL1", NOW)
        segs = parse(msg)
        assert list(segs) == ["MSH", "PID", "ORC", "OBR"]
        accession = build_study(order)[0].AccessionNumber
        assert segs["ORC"][3] == accession
        assert segs["OBR"][3] == accession
        assert segs["ORC"][1] == "NW"
        assert segs["ORC"][2] == segs["OBR"][2] != accession
        assert segs["MSH"][8] == "ORM^O01^ORM_O01"
        assert segs["MSH"][6] == "20261130123000+0000"
        assert segs["PID"][3] == f"{order.patient_id}^^^SYNTHMRN^MR"
        assert segs["ORC"][9] == "20261130" + f"{order.when.hour:02d}0000+0000"
        assert segs["OBR"][6] == segs["ORC"][9]
        assert segs["OBR"][4].startswith(order.loinc + "^")
        assert segs["OBR"][24] == order.modality
