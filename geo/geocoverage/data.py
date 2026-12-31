"""Load the committed municipality boundaries and projected population."""
from pathlib import Path

import geopandas as gpd
import pandas as pd


def load_municipalities(data_dir):
    data_dir = Path(data_dir)
    shapes = gpd.read_file(data_dir / "sp_municipalities.geojson")
    population = pd.read_csv(data_dir / "sp_population.csv", dtype={"code": str}, encoding="utf-8")
    unmatched = set(shapes["code"]) ^ set(population["code"])
    if unmatched:
        raise ValueError(f"unmatched municipality codes: {sorted(unmatched)}")
    return shapes.merge(population[["code", "population_2022_projected"]], on="code", validate="one_to_one")
