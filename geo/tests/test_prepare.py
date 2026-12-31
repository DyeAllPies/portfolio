import geopandas as gpd
import pandas as pd
import pytest
import shapely
from shapely.geometry import Polygon, box

from geocoverage import prepare


def boundaries():
    return gpd.GeoDataFrame(
        {
            "adm1_srcid": ["BR35", "BR35", "BR33"],
            "adm2_srcid": ["BR3500002", "BR3500001", "BR3300001"],
            "adm2_name": ["Second", "First", "Elsewhere"],
        },
        geometry=[box(1, 0, 2, 1), box(0, 0, 1, 1), box(5, 0, 6, 1)],
        crs="OGC:CRS84",
    )


def population(codes):
    return pd.DataFrame({
        "ADM1_PCODE": [code[:4] for code in codes],
        "ADM2_PCODE": codes,
        "T_TL": range(100, 100 + len(codes)),
    })


def test_cut_keeps_one_state(tmp_path):
    prepare.cut(boundaries(), population(["BR3500001", "BR3500002", "BR3300001"]), tmp_path)
    shapes = gpd.read_file(tmp_path / "sp_municipalities.geojson")
    assert list(shapes.columns) == ["code", "name", "geometry"]
    assert list(shapes["code"]) == ["BR3500001", "BR3500002"]
    assert (tmp_path / "sp_population.csv").read_bytes() == (
        b"code,name,population_2022_projected\nBR3500001,First,100\nBR3500002,Second,101\n"
    )


def test_cut_keeps_shared_edges(tmp_path):
    # Three municipalities meet at a node that lies within the tolerance of the west one's straight
    # edge. Simplifying each polygon on its own drops it from the west one only, which opens a gap.
    node = (1.0015, 0.5)
    three = gpd.GeoDataFrame(
        {"adm1_srcid": "BR35", "adm2_srcid": ["BR3500001", "BR3500002", "BR3500003"],
         "adm2_name": ["West", "South-east", "North-east"]},
        geometry=[
            Polygon([(0, 0), (1, 0), node, (1, 1), (0, 1)]),
            Polygon([(1, 0), (2, 0), (2, 0.5), node]),
            Polygon([node, (2, 0.5), (2, 1), (1, 1)]),
        ],
        crs="OGC:CRS84",
    )
    assert shapely.coverage_is_valid(three.geometry.to_numpy())
    prepare.cut(three, population(["BR3500001", "BR3500002", "BR3500003"]), tmp_path)
    shapes = gpd.read_file(tmp_path / "sp_municipalities.geojson")
    assert len(shapes) == 3
    simplified = shapes.geometry.to_numpy()
    assert shapely.coverage_is_valid(simplified)
    # coverage_is_valid does not report a gap, so check that no area between the three is lost.
    assert shapely.union_all(simplified).area == pytest.approx(2.0, abs=1e-4)


def test_cut_refuses_unmatched(tmp_path):
    with pytest.raises(ValueError, match="BR3500002"):
        prepare.cut(boundaries(), population(["BR3500001", "BR3300001"]), tmp_path)


def test_main_refuses_other_input(tmp_path):
    other = tmp_path / "other_boundaries.zip"
    other.write_bytes(b"not the published file")
    with pytest.raises(ValueError, match="other_boundaries.zip"):
        prepare.main(["--boundaries", str(other), "--population", str(other), "--out", str(tmp_path)])
