"""Seeded synthetic collection points, orders and point pairs. None of them is real."""
import geopandas as gpd
import numpy as np
import pyproj
import shapely


def _point_in(geometry, rng):
    min_x, min_y, max_x, max_y = geometry.bounds
    while True:
        point = shapely.Point(rng.uniform(min_x, max_x), rng.uniform(min_y, max_y))
        if geometry.contains(point):
            return point


def _draw(munis, n, rng, replace):
    """n municipalities drawn with probability weighted by projected population, one uniform point per draw.

    Without replace, the n municipalities are all different.
    """
    weights = munis["population_2022_projected"].to_numpy(dtype=float)
    rows = rng.choice(len(munis), size=n, replace=replace, p=weights / weights.sum())
    return gpd.GeoDataFrame(
        {"drawn_code": munis["code"].to_numpy()[rows], "synthetic": True},
        geometry=[_point_in(munis.geometry.iloc[row], rng) for row in rows],
        crs=munis.crs,
    )


def make_sites(munis, n=60, seed=54):
    rng = np.random.default_rng(seed)
    return _draw(munis, n, rng, replace=False)


def make_orders(munis, n=2000, seed=55):
    rng = np.random.default_rng(seed)
    return _draw(munis, n, rng, replace=True)


def make_pairs(area, n=10000, seed=56, min_km=1, max_km=100):
    """Two (n, 2) lon/lat arrays: both ends inside area, min_km to max_km apart."""
    rng = np.random.default_rng(seed)
    geod = pyproj.Geod(ellps="GRS80")
    min_x, min_y, max_x, max_y = area.bounds
    shapely.prepare(area)
    starts, ends = np.empty((0, 2)), np.empty((0, 2))
    while len(starts) < n:
        lon = rng.uniform(min_x, max_x, n)
        lat = rng.uniform(min_y, max_y, n)
        end_lon, end_lat, _ = geod.fwd(lon, lat, rng.uniform(0, 360, n), rng.uniform(min_km, max_km, n) * 1000)
        keep = shapely.contains_xy(area, lon, lat) & shapely.contains_xy(area, end_lon, end_lat)
        starts = np.vstack([starts, np.column_stack([lon, lat])[keep]])
        ends = np.vstack([ends, np.column_stack([end_lon, end_lat])[keep]])
    return starts[:n], ends[:n]
