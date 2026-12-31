# Data sources

The two files in `data/` are cut from two public datasets on the Humanitarian Data Exchange (HDX). They are the
only real data in this module; the collection points, orders and point pairs are synthetic.

Both datasets are licensed under Creative Commons Attribution for Intergovernmental Organisations
([CC BY-IGO](https://creativecommons.org/licenses/by/3.0/igo/)). **The two files in `data/` stay under
CC BY-IGO, not under the repository's `LICENSE`.**

## `data/sp_municipalities.geojson`

- Dataset: `cod-ab-bra` (Brazil subnational administrative boundaries), <https://data.humdata.org/dataset/cod-ab-bra>
- File: `bra_admin_boundaries.geojson.zip`, member `bra_admin2.geojson`
- Source: IBGE; published on HDX by OCHA
- Reference date: 2020-09-30
- Date of access: 2026-12-31
- sha256 of the zip: `66bff963671fb52f404b7141829025368cc1e48a09f96ab60d1d35140e439223`
- Attribution: Administrative boundaries of Brazil, IBGE, published by OCHA on HDX, CC BY-IGO.
- Changes: subset to São Paulo state (645 municipalities); two properties kept (`adm2_srcid` as `code`,
  `adm2_name` as `name`); shared edges simplified together at a tolerance of 0.002 degrees; coordinates rounded
  to 5 decimals.

## `data/sp_population.csv`

- Dataset: `cod-ps-bra` (Brazil subnational population statistics), <https://data.humdata.org/dataset/cod-ps-bra>
- File: `bra_admpop_adm2_2022.csv`
- Source: IBGE; published on HDX by UNFPA
- Reference year: 2022. The dataset describes these as **projected** population, not a census count
- Date of access: 2026-12-31
- sha256 of the CSV: `bb1917de8f8f4f61971faf2eaafd4ef9800e859218c96e940912373f6117f89c`
- Attribution: Subnational population statistics of Brazil, IBGE, published by UNFPA on HDX, CC BY-IGO.
- Changes: subset to São Paulo state (645 rows); two columns kept (the code and the total, `T_TL`, renamed to
  `population_2022_projected`); the municipality name from the boundary file added.

## Rebuilding the files

Download the two files from the pages above, then, from `geo/`:

```sh
python -m geocoverage.prepare --boundaries <zip> --population <csv> --out data
```

An input whose sha256 differs from the one above is refused.

## Effect of the simplification

Read on the committed file against the source boundaries, areas and distances in EPSG:5880:

- 645 geometries, all valid, and they still form a valid coverage (shared edges stay shared)
- pairwise overlap: 0 m²
- largest area change of one municipality: 1.88%
- largest Hausdorff distance to the original outline: 308 m
