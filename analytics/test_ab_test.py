"""Tests for ab_test.py. Counts are synthetic."""
import pytest

import ab_test


def test_needed_matches_standard():
    # 10% -> 12%, alpha .05, power .8: the standard two-proportion sample size
    assert ab_test.needed_per_arm(0.1, 0.2) == 3839


def test_interval_and_p():
    r = ab_test.analyze(1000, 100, 1000, 130)
    lo, hi = r["ci"]
    assert round(lo, 4) == 0.0021
    assert round(hi, 4) == 0.0579
    assert round(r["p"], 4) == 0.0355


def test_low_traffic_is_inconclusive():
    r = ab_test.analyze(1000, 100, 1000, 130)
    assert r["p"] < 0.05
    assert r["verdict"] == "inconclusive: too few sessions"


def test_large_sample_decides():
    r = ab_test.analyze(5000, 500, 5000, 600)
    assert r["verdict"] == "B differs from A"
    assert round(r["p"], 4) == 0.0014


def test_no_difference_found():
    r = ab_test.analyze(5000, 500, 5000, 500)
    assert r["verdict"] == "no difference found"
    assert r["diff"] == 0


def test_bad_counts_raise():
    with pytest.raises(ValueError):
        ab_test.analyze(0, 0, 5, 1)
    with pytest.raises(ValueError):
        ab_test.analyze(10, 11, 10, 1)


def test_report_has_verdict_line():
    text = ab_test.report(ab_test.analyze(1000, 100, 1000, 130))
    assert "verdict: inconclusive: too few sessions" in text
    assert "95% CI" in text


def test_zero_baseline_is_inconclusive():
    r = ab_test.analyze(100, 0, 100, 5)
    assert r["verdict"] == "inconclusive: no baseline rate"
    assert r["needed"] is None
