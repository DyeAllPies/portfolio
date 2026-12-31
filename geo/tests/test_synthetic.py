import geopandas as gpd
import pytest
from shapely.geometry import box

from geocoverage.synthetic import make_orders, make_sites


@pytest.mark.parametrize("make", [make_sites, make_orders])
def test_synthetic_reproducible(make):
    munis = gpd.GeoDataFrame(
        {"code": ["A", "B", "C", "D"], "population_2022_projected": [10, 20, 30, 40]},
        geometry=[box(x, 0, x + 1, 1) for x in range(4)],
        crs="OGC:CRS84",
    )
    first, again, other = make(munis, n=3, seed=1), make(munis, n=3, seed=1), make(munis, n=3, seed=2)
    assert first.geometry.to_wkt().tolist() == again.geometry.to_wkt().tolist()
    assert first.geometry.to_wkt().tolist() != other.geometry.to_wkt().tolist()
    home = munis.set_index("code").geometry
    assert all(home[code].contains(point) for code, point in zip(first["drawn_code"], first.geometry))
    assert first["synthetic"].all()
