# Analytics

A Power BI report on turnaround and abnormal-result rates over the gateway's results, kept as a **Power BI Project** (`.pbip`). The model is TMDL and the report is PBIR, so every measure and visual is a text file that diffs in git.

![The report](powerbi/report.png)

- `generate.py` sends 400 synthetic ORU^R01 messages through the gateway: CBC and glucose orders over 60 days, from three care units. It exports the results to `results.csv`, which holds 956 results for 80 patients.
- `powerbi/LabResults.pbip` opens the report in Power BI Desktop:
  - **Model:** `LabResults.SemanticModel/definition/tables/results.tmdl`. Power Query loads the CSV and converts the timestamps to UTC, so turnaround is right across timezone offsets.
  - **Measures:** abnormal rate, plus median, P90 and within-target turnaround. Turnaround is computed once per order, not per result row.
  - **Report:** `LabResults.Report/definition/`. One page holds seven cards, a table by care unit, a table by test, abnormal rate by test, and turnaround by care unit.
- `measures.dax` holds the same columns and measures as plain DAX, for reading.
- `check_measures.py` computes every measure in plain Python and writes `expected.md`.

## Checked

The measures were queried with DAX against the refreshed model through Power BI Desktop's local engine. All 40 values in `expected.md` matched: the overall row, the three care units and the four tests. The screenshot above shows the same values in the visuals.

## Open it

1. Open `powerbi/LabResults.pbip` in Power BI Desktop.
2. Under **Transform data > Edit parameters**, set `DataFolder` to this folder's full path. The repository ships a generic default.
3. Refresh.

The GA4 wiring (consent banner, three events, an A/B layout switch) lives in `admin-panel/`; the live reports follow once the demo is public.

## A/B result (upload form layout)

`ab_test.py` turns the per-variant counts into a verdict. It uses only the Python standard library:

```
python analytics/ab_test.py --a SESSIONS UPLOADS --b SESSIONS UPLOADS [--lift 0.2]
python -m pytest analytics/test_ab_test.py -q
```

It prints the two rates, the difference with its 95% interval, the two-sided p, the sessions needed per arm, and one verdict:

- `inconclusive: too few sessions`: either arm has fewer sessions than the plan needs. This is checked before p, so a lucky p below 0.05 at low traffic is still inconclusive.
- `inconclusive: no baseline rate`: variant A has no uploads, or its rate is too high for the planned lift to fit under 100%, so no sample size can be planned.
- `B differs from A`: both arms reached the planned size and p is below 0.05.
- `no difference found`: both arms reached the planned size and p is 0.05 or above.

The plan is to detect a relative lift of 20% (10% to 12% uploads per session) at a 5% significance level and 80% power, which needs 3,839 sessions per arm.

No result is reported yet: no GA4 property or traffic exists, and every count the tests use is synthetic. The result goes here once there is traffic, as measured, even if it is too low to decide.
