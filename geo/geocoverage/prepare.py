"""Cut the two source files down to São Paulo state. See DATA.md for the sources.

python -m geocoverage.prepare --boundaries <zip> --population <csv> --out data
"""
import argparse
import hashlib
import io
import zipfile
from pathlib import Path

import geopandas as gpd
import pandas as pd
import shapely

BOUNDARIES_SHA256 = "66bff963671fb52f404b7141829025368cc1e48a09f96ab60d1d35140e439223"
POPULATION_SHA256 = "bb1917de8f8f4f61971faf2eaafd4ef9800e859218c96e940912373f6117f89c"
MEMBER = "bra_admin2.geojson"


def cut(boundaries_gdf, population_df, out_dir, tolerance=0.002):
    shapes = boundaries_gdf[boundaries_gdf["adm1_srcid"] == "BR35"]
    population = population_df[population_df["ADM1_PCODE"] == "BR35"]
    missing = set(shapes["adm2_srcid"]) ^ set(population["ADM2_PCODE"])
    if missing:
        raise ValueError(f"municipality codes in only one input: {sorted(missing)}")
    shapes = shapes.sort_values("adm2_srcid")
    # coverage_simplify keeps shared edges shared, so neighbours do not overlap or part.
    geometry = shapely.coverage_simplify(shapes.geometry.to_numpy(), tolerance)
    geometry = shapely.set_precision(geometry, 1e-5)
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    result = gpd.GeoDataFrame(
        {"code": shapes["adm2_srcid"].to_numpy(), "name": shapes["adm2_name"].to_numpy()},
        geometry=geometry,
        crs=shapes.crs,
    )
    result.to_file(out_dir / "sp_municipalities.geojson", driver="GeoJSON", COORDINATE_PRECISION=5)
    counts = population.set_index("ADM2_PCODE")["T_TL"]
    table = pd.DataFrame(result[["code", "name"]])
    table["population_2022_projected"] = counts.loc[table["code"]].to_numpy()
    table.to_csv(out_dir / "sp_population.csv", index=False, encoding="utf-8", lineterminator="\n")


def _checked_bytes(path, expected):
    path = Path(path)
    content = path.read_bytes()
    if hashlib.sha256(content).hexdigest() != expected:
        raise ValueError(f"{path.name}: sha256 is not {expected}")
    return content


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--boundaries", required=True, help="bra_admin_boundaries.geojson.zip")
    parser.add_argument("--population", required=True, help="bra_admpop_adm2_2022.csv")
    parser.add_argument("--out", required=True, help="output directory")
    args = parser.parse_args(argv)
    boundaries = _checked_bytes(args.boundaries, BOUNDARIES_SHA256)
    population = _checked_bytes(args.population, POPULATION_SHA256)
    with zipfile.ZipFile(io.BytesIO(boundaries)) as archive:
        shapes = gpd.read_file(io.BytesIO(archive.read(MEMBER)))
    cut(shapes, pd.read_csv(io.BytesIO(population), encoding="utf-8-sig"), args.out)


if __name__ == "__main__":
    main()
