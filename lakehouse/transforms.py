"""Bronze, silver, quarantine and gold over Delta tables.

Every function takes the caller's session and SQL table identifiers, so the same
code serves a local directory (delta.`<path>`) and a catalog schema.
"""

from __future__ import annotations

from dataclasses import dataclass

from delta.tables import DeltaTable
from pyspark.sql import Column, DataFrame, SparkSession, Window
from pyspark.sql import functions as F

BASE_COLUMNS = [
    "observation_id", "patient_id", "order_id", "care_unit", "loinc", "test", "value", "unit",
    "ref_low", "ref_high", "flag", "status", "collected_at", "resulted_at",
]
OPTIONAL_COLUMNS = {"specimen_type": "STRING"}
CARE_UNITS = ["Outpatient", "Emergency", "Inpatient"]
# Turnaround targets in minutes. Kept apart from analytics/check_measures.py, which checks them.
TARGET_MIN = {"Emergency": 60, "Inpatient": 180}
DEFAULT_TARGET_MIN = 240

_NUMBERS = ["value", "ref_low", "ref_high"]
_TIMES = ["collected_at", "resulted_at"]
_NULL_MARKER = "\u0000null"
_CORRUPT = "_corrupt_record"


@dataclass(frozen=True)
class Tables:
    bronze: str
    silver: str
    quarantine: str
    gold_turnaround: str
    gold_abnormal: str

    @classmethod
    def under_dir(cls, path: str) -> Tables:
        return cls(**{name: f"delta.`{path}/{name}`" for name in cls.__dataclass_fields__})

    @classmethod
    def under_schema(cls, schema: str) -> Tables:
        return cls(**{name: f"{schema}.lakehouse_{name}" for name in cls.__dataclass_fields__})


def read_batch(spark: SparkSession, csv_path: str) -> tuple[DataFrame, list[str]]:
    """Return the batch and the optional columns its header holds.

    The batch is all strings, with a row_hash and a `malformed` mark on each line that does not
    hold one field per header column or holds an odd number of quote characters.
    """
    header = spark.read.option("header", True).option("escape", '"').csv(csv_path).columns
    missing = [c for c in BASE_COLUMNS if c not in header]
    if missing:
        raise ValueError(f"missing column(s): {', '.join(missing)}")
    unknown = [c for c in header if c not in BASE_COLUMNS and c not in OPTIONAL_COLUMNS]
    if unknown:
        raise ValueError(f"unknown column(s): {', '.join(unknown)}")
    present = [c for c in OPTIONAL_COLUMNS if c in header]

    # Read line by line: the CSV reader drops surplus fields and does not say which line had them.
    lines = spark.read.text(csv_path).where(~F.col("value").rlike(r"^\s*$"))
    lines = lines.where(F.col("value") != lines.first()["value"])  # the header
    ddl = ", ".join(f"`{c}` STRING" for c in [*header, _CORRUPT])
    parsed = F.from_csv("value", ddl, {"escape": '"', "columnNameOfCorruptRecord": _CORRUPT})
    df = lines.select(F.col("value").alias("line"), parsed.alias("row")).select("line", "row.*")
    # Counted on `line`: the CSV has its own `value` column.
    quotes = F.length("line") - F.length(F.regexp_replace("line", '"', ""))
    df = df.withColumn("malformed", F.col(_CORRUPT).isNotNull() | (quotes % 2 == 1))

    for name, sql_type in OPTIONAL_COLUMNS.items():
        if name not in header:
            df = df.withColumn(name, F.lit(None).cast(sql_type))
    columns = BASE_COLUMNS + list(OPTIONAL_COLUMNS)
    parts = [F.coalesce(F.col(c), F.lit(_NULL_MARKER)) for c in columns]
    # A malformed line also hashes its own text, so it never passes for the same row in good form.
    # concat_ws skips the null a good line gives here.
    parts.append(F.when(F.col("malformed"), F.col("line")))
    hashed = F.sha2(F.concat_ws("\u001f", *parts), 256)
    return df.select(*columns, "malformed", hashed.alias("row_hash")).dropDuplicates(["row_hash"]), present


def create_tables(spark: SparkSession, tables: Tables) -> None:
    """Create any missing table. Optional columns arrive later, through evolve_schema."""
    def create(table: str, columns: list[tuple[str, str]]) -> None:
        ddl = ", ".join(f"`{name}` {sql_type}" for name, sql_type in columns)
        spark.sql(f"CREATE TABLE IF NOT EXISTS {table} ({ddl}) USING DELTA")

    raw = [(c, "STRING") for c in BASE_COLUMNS]
    typed = [(c, "DOUBLE" if c in _NUMBERS else "TIMESTAMP" if c in _TIMES else "STRING") for c in BASE_COLUMNS]
    loaded = [("batch_seq", "INT"), ("row_hash", "STRING")]
    create(tables.bronze, raw + loaded)
    create(tables.silver, typed + [("tat_min", "INT")] + loaded)
    create(tables.quarantine, raw + loaded + [("reason", "STRING")])
    create(tables.gold_turnaround, [
        ("care_unit", "STRING"), ("orders", "BIGINT"), ("median_tat_min", "DOUBLE"),
        ("p90_tat_min", "DOUBLE"), ("within_target_pct", "DOUBLE")])
    create(tables.gold_abnormal, [
        ("slice", "STRING"), ("key", "STRING"), ("results", "BIGINT"),
        ("abnormal", "BIGINT"), ("abnormal_rate", "DOUBLE")])


def evolve_schema(spark: SparkSession, tables: Tables, present: list[str]) -> None:
    """Add each optional column the batch brings to the tables that lack it."""
    for table in (tables.bronze, tables.silver, tables.quarantine):
        existing = spark.table(table).columns
        for name in present:
            if name not in existing:
                spark.sql(f"ALTER TABLE {table} ADD COLUMNS (`{name}` {OPTIONAL_COLUMNS[name]})")


def delta_table(spark: SparkSession, table: str) -> DeltaTable:
    if table.startswith("delta.`"):
        return DeltaTable.forPath(spark, table[len("delta.`"):-1])
    return DeltaTable.forName(spark, table)


def _column_map(spark: SparkSession, table: str) -> dict[str, Column]:
    """Source-to-target map over the columns the target table has."""
    return {f"`{c}`": F.col(f"s.`{c}`") for c in spark.table(table).columns}


def _insert_new(spark: SparkSession, table: str, source: DataFrame) -> None:
    (delta_table(spark, table).alias("t")
     .merge(source.alias("s"), "t.row_hash = s.row_hash")
     .whenNotMatchedInsert(values=_column_map(spark, table))
     .execute())


def load_bronze(spark: SparkSession, batch: DataFrame, batch_seq: int, tables: Tables) -> None:
    _insert_new(spark, tables.bronze, batch.withColumn("batch_seq", F.lit(batch_seq)))


def validate(batch: DataFrame) -> tuple[DataFrame, DataFrame]:
    """Split the batch into good rows and bad rows, each bad row with the first reason that applies."""
    def blank(c: str) -> Column:
        return F.col(c).isNull() | (F.trim(F.col(c)) == "")

    def holds(condition: Column) -> Column:
        # A comparison with null is not true, so it never lets a row through.
        return F.coalesce(condition, F.lit(False))

    value, low, high = [F.col(c).try_cast("double") for c in _NUMBERS]
    collected, resulted = [F.col(c).try_cast("timestamp") for c in _TIMES]
    expected_flag = F.when(value < low, "L").when(value > high, "H").otherwise("N")

    reason = (
        F.when(F.col("malformed"), "wrong_field_count")
        .when(blank("observation_id") | blank("patient_id") | blank("order_id"), "missing_key")
        .when(~holds(F.col("care_unit").isin(CARE_UNITS)), "unknown_care_unit")
        .when(~holds(F.col("status").isin("final", "corrected")), "bad_status")
        .when(value.isNull() | low.isNull() | high.isNull()
              | F.isnan(value) | F.isnan(low) | F.isnan(high), "bad_number")
        .when(collected.isNull() | resulted.isNull(), "bad_timestamp")
        .when(resulted < collected, "resulted_before_collected")
        .when(~holds(F.col("flag") == expected_flag), "flag_mismatch")
    )
    marked = batch.withColumn("reason", reason)
    otherwise_good = marked.where(F.col("reason").isNull()).drop("reason")
    # Rows are already unique on row_hash, so a repeated id means the rows disagree.
    counted = otherwise_good.withColumn("same_id", F.count("*").over(Window.partitionBy("observation_id")))
    good = counted.where("same_id = 1").drop("same_id")
    conflicting = (counted.where("same_id > 1").drop("same_id")
                   .withColumn("reason", F.lit("conflicting_duplicate")))
    bad = marked.where(F.col("reason").isNotNull()).unionByName(conflicting)
    return good, bad


def merge_silver(spark: SparkSession, good: DataFrame, batch_seq: int, tables: Tables) -> None:
    typed = good
    for c in _NUMBERS:
        typed = typed.withColumn(c, F.col(c).try_cast("double"))
    for c in _TIMES:
        typed = typed.withColumn(c, F.col(c).try_cast("timestamp"))
    seconds = F.unix_timestamp("resulted_at") - F.unix_timestamp("collected_at")
    typed = (typed.withColumn("tat_min", F.floor(seconds / 60).cast("int"))
             .withColumn("batch_seq", F.lit(batch_seq)))

    update = _column_map(spark, tables.silver)
    for c in OPTIONAL_COLUMNS:
        if f"`{c}`" in update:
            # A batch without the column must not blank a value an earlier one supplied.
            update[f"`{c}`"] = F.coalesce(F.col(f"s.`{c}`"), F.col(f"t.`{c}`"))
    (delta_table(spark, tables.silver).alias("t")
     .merge(typed.alias("s"), "t.observation_id = s.observation_id")
     # Only a later batch may change a row, so replaying an old one reverts nothing. An unchanged
     # re-send counts too: it moves batch_seq on, so a late batch between the two changes nothing.
     .whenMatchedUpdate(condition="s.batch_seq > t.batch_seq", set=update)
     .whenNotMatchedInsert(values=_column_map(spark, tables.silver))
     .execute())


def merge_quarantine(spark: SparkSession, bad: DataFrame, batch_seq: int, tables: Tables) -> None:
    _insert_new(spark, tables.quarantine, bad.withColumn("batch_seq", F.lit(batch_seq)))


def _overwrite(spark: SparkSession, table: str, df: DataFrame) -> None:
    view = "lakehouse_gold_source"
    df.createOrReplaceTempView(view)
    spark.sql(f"INSERT OVERWRITE {table} SELECT * FROM {view}")
    spark.catalog.dropTempView(view)


def build_gold(spark: SparkSession, tables: Tables) -> None:
    """Recompute both gold tables from all of silver."""
    silver = spark.table(tables.silver)

    orders = silver.groupBy("order_id").agg(F.max("care_unit").alias("care_unit"), F.max("tat_min").alias("tat_min"))
    target = F.lit(DEFAULT_TARGET_MIN)
    for unit, minutes in TARGET_MIN.items():
        target = F.when(F.col("care_unit") == unit, minutes).otherwise(target)
    orders = orders.withColumn("within", (F.col("tat_min") <= target).cast("double"))
    turnaround = (orders.unionByName(orders.withColumn("care_unit", F.lit("All")))
                  .groupBy("care_unit")
                  .agg(F.count("*").alias("orders"),
                       F.percentile("tat_min", 0.5).alias("median_tat_min"),
                       F.percentile("tat_min", 0.9).alias("p90_tat_min"),
                       F.avg("within").alias("within_target_pct")))
    _overwrite(spark, tables.gold_turnaround, turnaround)

    def sliced(name: str, key: Column) -> DataFrame:
        return silver.select(F.lit(name).alias("slice"), key.alias("key"), "flag")

    abnormal = (sliced("all", F.lit("All"))
                .unionByName(sliced("care_unit", F.col("care_unit")))
                .unionByName(sliced("test", F.col("test")))
                .groupBy("slice", "key")
                .agg(F.count("*").alias("results"),
                     F.sum((F.col("flag") != "N").cast("long")).alias("abnormal"))
                .withColumn("abnormal_rate", F.col("abnormal") / F.col("results")))
    _overwrite(spark, tables.gold_abnormal, abnormal)


def run_batch(spark: SparkSession, csv_path: str, batch_seq: int, tables: Tables) -> None:
    batch, present = read_batch(spark, csv_path)  # rejects a bad header before anything is written
    create_tables(spark, tables)
    evolve_schema(spark, tables, present)
    load_bronze(spark, batch, batch_seq, tables)
    good, bad = validate(batch)
    merge_silver(spark, good, batch_seq, tables)
    merge_quarantine(spark, bad, batch_seq, tables)
    build_gold(spark, tables)
