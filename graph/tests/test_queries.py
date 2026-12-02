from labgraph.project import project_once
from labgraph.queries import shared_abnormal, trend

A = "pat-SYNTHMRN-SYN000123"
B = "pat-SYNTHMRN-SYN000456"


def test_shared_abnormal(driver, http):
    project_once(http, driver)
    assert shared_abnormal(driver) == [
        {"loinc": "718-7", "name": "Hemoglobin [Mass/volume] in Blood", "patients": 2, "patient_ids": [A, B]},
        {
            "loinc": "777-3",
            "name": "Platelets [#/volume] in Blood by Automated count",
            "patients": 2,
            "patient_ids": [A, B],
        },
    ]


def test_trend_is_time_ordered(driver, http):
    project_once(http, driver)
    assert trend(driver, A, "777-3") == [
        {"time": "2026-11-30T12:00:00-03:00", "value": 452, "unit": "10*3/uL", "flag": "H"},
        {"time": "2026-12-01T12:00:00-03:00", "value": 480, "unit": "10*3/uL", "flag": "H"},
    ]
