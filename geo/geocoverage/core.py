"""CRS checks, the spatial join and straight-line distances."""
import geopandas as gpd
import numpy as np
import pyproj

# Lambert conformal conic centred on the state. One UTM zone does not cover it.
METRIC_CRS = "+proj=lcc +lat_1=-20.5 +lat_2=-24.5 +lat_0=-22.5 +lon_0=-48.6 +ellps=GRS80 +units=m"
FAR_KM = 30


class WrongCRS(ValueError):
    """The layer is not in the CRS the calculation needs."""


def to_metric(gdf):
    if gdf.crs is None:
        raise WrongCRS("the layer has no CRS, so it cannot be projected")
    return gdf.to_crs(METRIC_CRS)


def require_metric(gdf):
    if gdf.crs is None or not gdf.crs.equals(METRIC_CRS):
        raise WrongCRS("project the layer with to_metric() before measuring distances")


def assign_municipality(points, munis):
    """One row per point with the code and name of the municipality it falls in.

    A point on a shared boundary matches two municipalities and keeps the lowest code.
    """
    joined = gpd.sjoin(points, munis[["code", "name", "geometry"]], how="left", predicate="intersects")
    joined = joined.sort_values("code", kind="stable")
    joined = joined[~joined.index.duplicated(keep="first")]
    return joined.loc[points.index].drop(columns="index_right")


def nearest_km(points, sites):
    """Straight-line distance in kilometres from each point to the nearest site."""
    require_metric(points)
    require_metric(sites)
    if len(sites) == 0:
        raise ValueError("there are no sites to measure a distance to")
    return points.geometry.distance(sites.geometry.union_all()) / 1000


def coverage(munis, sites, far_km=FAR_KM):
    """Distance from each municipality's representative point to the nearest site."""
    require_metric(munis)
    require_metric(sites)
    inside = gpd.GeoDataFrame(geometry=munis.geometry.representative_point())
    result = munis.copy()
    result["distance_km"] = nearest_km(inside, sites)
    result["far"] = result["distance_km"] > far_km
    return result


def distance_error(crs, lonlat_a, lonlat_b):
    """Mean and max percent difference between projected and geodesic distances.

    lonlat_a and lonlat_b are (n, 2) arrays of longitude and latitude, paired by row.
    """
    a = np.asarray(lonlat_a, dtype=float)
    b = np.asarray(lonlat_b, dtype=float)
    transformer = pyproj.Transformer.from_crs("EPSG:4326", crs, always_xy=True)
    ax, ay = transformer.transform(a[:, 0], a[:, 1])
    bx, by = transformer.transform(b[:, 0], b[:, 1])
    geodesic = pyproj.Geod(ellps="GRS80").inv(a[:, 0], a[:, 1], b[:, 0], b[:, 1])[2]
    percent = np.abs(np.hypot(bx - ax, by - ay) - geodesic) / geodesic * 100
    return float(percent.mean()), float(percent.max())
