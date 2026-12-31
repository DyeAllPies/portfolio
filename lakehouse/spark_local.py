"""The local Spark session with Delta Lake. Databricks brings its own session."""

from delta import configure_spark_with_delta_pip
from pyspark.sql import SparkSession


def local_session() -> SparkSession:
    builder = (
        SparkSession.builder.appName("lakehouse")
        .master("local[2]")
        .config("spark.sql.extensions", "io.delta.sql.DeltaSparkSessionExtension")
        .config("spark.sql.catalog.spark_catalog", "org.apache.spark.sql.delta.catalog.DeltaCatalog")
        .config("spark.sql.shuffle.partitions", "2")
        # Delta rebuilds a table's state with 50 partitions by default; these tables are tiny.
        .config("spark.databricks.delta.snapshotPartitions", "2")
        # Loopback only: the container runs with no network.
        .config("spark.driver.host", "127.0.0.1")
        .config("spark.driver.bindAddress", "127.0.0.1")
        .config("spark.ui.enabled", "false")
        .config("spark.sql.session.timeZone", "UTC")
    )
    return configure_spark_with_delta_pip(builder).getOrCreate()


if __name__ == "__main__":
    local_session().stop()
