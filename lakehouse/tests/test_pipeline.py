"""The pipeline against expectations worked out in plain Python from results.csv."""

import csv
from collections import defaultdict

import pytest

from batches import CORRECTIONS, SOURCE, write_batches
from check_measures import measures
from spark_local import local_session
from transforms import BASE_COLUMNS, Tables, run_batch


@pytest.fixture(scope="session")
def spark():
    session = local_session()
    yield session
    session.stop()


@pytest.fixture(scope="session")
def batches(tmp_path_factory):
    return write_batches(tmp_path_factory.mktemp("batches"))


@pytest.fixture
def tables(tmp_path):
    return Tables.under_dir(str(tmp_path / "tables"))


def load(spark, batches, tables, *order):
    for batch_seq in order:
        run_batch(spark, batches[batch_seq - 1], batch_seq, tables)


def snapshot(spark, tables):
    return {name: sorted((tuple(r) for r in spark.table(getattr(tables, name)).collect()), key=repr)
            for name in Tables.__dataclass_fields__}


def corrected_source():
    with SOURCE.open(newline="", encoding="utf-8") as f:
        rows = list(csv.DictReader(f))
    for r in rows:
        if r["observation_id"] in CORRECTIONS:
            r["value"], r["flag"] = CORRECTIONS[r["observation_id"]]
    return rows


def test_gold_matches_independent_calculation(spark, batches, tables):
    load(spark, batches, tables, 1, 2)
    slices = {("all", "All"): corrected_source()}
    grouped = defaultdict(list)
    for r in slices[("all", "All")]:
        grouped[("care_unit", r["care_unit"])].append(r)
        grouped[("test", r["test"])].append(r)
    slices.update(grouped)

    expected_abnormal, expected_turnaround = {}, {}
    for (kind, key), rows in slices.items():
        m = measures(rows)
        expected_abnormal[(kind, key)] = (m["Results"], m["Abnormal Results"], m["Abnormal Rate"])
        if kind != "test":
            expected_turnaround[key] = (m["Orders"], m["Median TAT (min)"], m["P90 TAT (min)"], m["Within Target %"])

    abnormal = {(r["slice"], r["key"]): (str(r["results"]), str(r["abnormal"]), f"{r['abnormal_rate']:.1%}")
                for r in spark.table(tables.gold_abnormal).collect()}
    turnaround = {r["care_unit"]: (str(r["orders"]), f"{r['median_tat_min']:g}", f"{r['p90_tat_min']:.1f}",
                                   f"{r['within_target_pct']:.1%}")
                  for r in spark.table(tables.gold_turnaround).collect()}
    assert abnormal == expected_abnormal
    assert turnaround == expected_turnaround


def test_second_run_changes_nothing(spark, batches, tables):
    load(spark, batches, tables, 1, 2)
    before = snapshot(spark, tables)
    assert len(before["bronze"]) == 993
    assert len(before["silver"]) == 956
    assert len(before["quarantine"]) == 8
    load(spark, batches, tables, 2, 1)
    assert snapshot(spark, tables) == before


def test_older_batch_does_not_revert_corrections(spark, batches, tables):
    load(spark, batches, tables, 2, 1)
    silver = {r["observation_id"]: r for r in spark.table(tables.silver).collect()}
    assert len(silver) == 956
    assert silver["GEN00001-1-1"]["value"] == 16.4
    for observation_id, (value, flag) in CORRECTIONS.items():
        row = silver[observation_id]
        assert (row["value"], row["flag"], row["status"]) == (float(value), flag, "corrected")


def write_lines(path, header, *lines):
    path.write_text("\n".join([",".join(header), *lines]) + "\n", encoding="utf-8")
    return str(path)


def test_late_batch_does_not_overwrite_a_higher_one(spark, tables, tmp_path):
    row = corrected_source()[-1]
    other = dict(row, value=row["ref_low"], flag="N")
    assert other["value"] != row["value"]
    original = write_lines(tmp_path / "original.csv", BASE_COLUMNS, ",".join(row[c] for c in BASE_COLUMNS))
    changed = write_lines(tmp_path / "changed.csv", BASE_COLUMNS, ",".join(other[c] for c in BASE_COLUMNS))
    run_batch(spark, original, 1, tables)
    for path, batch_seq in ((original, 3), (changed, 2), (original, 3)):
        run_batch(spark, path, batch_seq, tables)
        [stored] = spark.table(tables.silver).collect()
        assert (stored["value"], stored["batch_seq"]) == (float(row["value"]), 3)


def test_wrong_field_count_is_quarantined(spark, tables, tmp_path):
    header = BASE_COLUMNS + ["specimen_type"]

    def line(**changes):
        row = {**corrected_source()[-1], "specimen_type": "BLD", **changes}
        return ",".join(row[c] for c in header)

    good = line(observation_id="GOOD")
    path = write_lines(
        tmp_path / "fields.csv", header,
        good,
        good + ",surplus",
        good.rsplit(",", 1)[0],  # short by the optional last column
        line(observation_id="SPLIT-LAST", specimen_type='"BL\nD"'),
        line(observation_id="SPLIT-MIDDLE", test='"Glu\ncose"'),
    )
    run_batch(spark, path, 1, tables)
    assert [r["observation_id"] for r in spark.table(tables.silver).collect()] == ["GOOD"]
    reasons = [r["reason"] for r in spark.table(tables.quarantine).collect()]
    assert reasons == ["wrong_field_count"] * 6  # surplus, short, and two halves of each split row
    before = snapshot(spark, tables)
    run_batch(spark, path, 1, tables)
    assert snapshot(spark, tables) == before


def test_bad_rows_are_quarantined(spark, batches, tables):
    load(spark, batches, tables, 1, 2)
    quarantined = spark.table(tables.quarantine).collect()
    assert sorted((r["observation_id"], r["reason"]) for r in quarantined) == [
        ("BAD-DUP", "conflicting_duplicate"),
        ("BAD-DUP", "conflicting_duplicate"),
        ("BAD-FLAG", "flag_mismatch"),
        ("BAD-KEY", "missing_key"),
        ("BAD-NUMBER", "bad_number"),
        ("BAD-ORDER", "resulted_before_collected"),
        ("BAD-TIME", "bad_timestamp"),
        ("BAD-UNIT", "unknown_care_unit"),
    ]
    silver = spark.table(tables.silver)
    assert silver.where("observation_id LIKE 'BAD-%'").count() == 0
    assert silver.count() == 956


def test_schema_change_adds_specimen_type(spark, batches, tables):
    load(spark, batches, tables, 1)
    assert spark.table(tables.silver).columns.count("specimen_type") == 0
    load(spark, batches, tables, 2)
    silver = spark.table(tables.silver)
    assert "specimen_type" in silver.columns
    specimen = {r["observation_id"]: r["specimen_type"] for r in silver.collect()}
    assert specimen["GEN00001-1-2"] == "BLD"
    assert specimen["GEN00002-1-1"] is None


def test_unknown_column_is_rejected(spark, batches, tables, tmp_path):
    load(spark, batches, tables, 1)
    before = snapshot(spark, tables)
    row = dict(corrected_source()[-1], observation_id="NEW-ROW", surprise="x")
    path = tmp_path / "surprise.csv"
    with path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=BASE_COLUMNS + ["surprise"])
        writer.writeheader()
        writer.writerow(row)
    with pytest.raises(ValueError, match="surprise"):
        run_batch(spark, str(path), 2, tables)
    assert snapshot(spark, tables) == before
