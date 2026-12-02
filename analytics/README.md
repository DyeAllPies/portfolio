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
