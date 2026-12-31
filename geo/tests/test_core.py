import geopandas as gpd
import pytest
from shapely.geometry import Point, box

from geocoverage.core import (METRIC_CRS, WrongCRS, assign_municipality, coverage, nearest_km,
                              require_metric, to_metric)


def layer(geometry, crs=METRIC_CRS, **columns):
    return gpd.GeoDataFrame(columns, geometry=geometry, crs=crs)


def test_known_distance():
    km = nearest_km(layer([Point(0, 0)]), layer([Point(3000, 4000)]))
    assert km.iloc[0] == pytest.approx(5.0)


def test_no_sites_refused():
    with pytest.raises(ValueError, match="no sites"):
        coverage(layer([box(0, 0, 1, 1)]), layer([Point(0, 0)]).iloc[:0])


def test_projection_matches_geodesic():
    cities = layer([Point(-46.6333, -23.5505), Point(-47.0608, -22.9056)], crs="OGC:CRS84")
    projected = to_metric(cities).geometry
    assert projected.iloc[0].distance(projected.iloc[1]) == pytest.approx(83757.7, rel=0.001)


def test_wrong_crs_refused():
    for crs in ("OGC:CRS84", None, "EPSG:31983"):
        with pytest.raises(WrongCRS):
            require_metric(layer([Point(0, 0)], crs=crs))
    with pytest.raises(WrongCRS):
        to_metric(layer([Point(0, 0)], crs=None))


def test_boundary_point():
    squares = layer([box(1, 0, 2, 1), box(0, 0, 1, 1)], code=["B", "A"], name=["east", "west"])
    assigned = assign_municipality(layer([Point(1, 0.5), Point(1.5, 0.5)]), squares)
    assert list(assigned["code"]) == ["A", "B"]


def test_far_threshold():
    # Squares whose centres are 29, 30 and 31 km east of the one site.
    squares = layer([box(x - 100, -100, x + 100, 100) for x in (29000, 30000, 31000)])
    result = coverage(squares, layer([Point(0, 0)]), far_km=30)
    assert list(result["distance_km"]) == pytest.approx([29, 30, 31])
    assert list(result["far"]) == [False, False, True]
