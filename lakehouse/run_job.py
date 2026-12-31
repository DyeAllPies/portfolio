"""Run the pipeline for one batch, or the three-run demo.

  python run_job.py --demo
  python run_job.py --input batch1.csv --batch 1 --tables-dir /tmp/lake
  python run_job.py --input batch1.csv --batch 1 --schema workspace.default
"""

from __future__ import annotations

import argparse
import tempfile

from transforms import Tables, run_batch


def show_gold(spark, tables: Tables) -> None:
    spark.table(tables.gold_turnaround).orderBy("care_unit").show(truncate=False)
    spark.table(tables.gold_abnormal).orderBy("slice", "key").show(truncate=False)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--input", help="batch CSV")
    parser.add_argument("--batch", type=int, help="batch sequence number; a higher one may correct a lower one")
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--tables-dir", help="keep the Delta tables in this local directory")
    target.add_argument("--schema", help="keep the Delta tables in this catalog schema")
    target.add_argument("--demo", action="store_true", help="run batch 1, batch 2 and batch 2 again in a temp dir")
    args = parser.parse_args()
    if args.demo and (args.input or args.batch is not None):
        parser.error("--demo takes no --input or --batch")
    if not args.demo and (args.input is None or args.batch is None):
        parser.error("--input and --batch are required")

    if args.schema:
        from pyspark.sql import SparkSession

        spark = SparkSession.builder.getOrCreate()
    else:
        from spark_local import local_session

        spark = local_session()

    if args.demo:
        from batches import write_batches

        with tempfile.TemporaryDirectory() as work:
            first, second = write_batches(work)
            tables = Tables.under_dir(f"{work}/tables")
            for path, batch_seq in ((first, 1), (second, 2), (second, 2)):
                run_batch(spark, path, batch_seq, tables)
                counts = {name: spark.table(getattr(tables, name)).count()
                          for name in ("bronze", "silver", "quarantine")}
                print(f"batch {batch_seq}: {counts}")
                show_gold(spark, tables)
        return

    tables = Tables.under_schema(args.schema) if args.schema else Tables.under_dir(args.tables_dir)
    run_batch(spark, args.input, args.batch, tables)
    show_gold(spark, tables)


if __name__ == "__main__":
    main()
