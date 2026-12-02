# imaging

All data here is synthetic: no real image, no real header, no real patient. Every instance says so in `ImageComments`, and every patient name starts `TESTPATIENT`.

Synthetic DICOM studies are stored in an Orthanc PACS over DICOMweb (STOW-RS) and read back (QIDO-RS, WADO-RS). The gateway maps them to FHIR `ImagingStudy`. This module is the Python side: a study generator, a small DICOMweb client, an HL7 ORM order builder and a seeder.

## Contract with the gateway

- Accession number: DICOM `AccessionNumber` (0008,0050) = HL7 ORM `OBR-3` and `ORC-3` (filler order number), for example `ACC7001`.
- Patient: `PatientID` (0010,0020) `SYN000123`, `IssuerOfPatientID` (0010,0021) `SYNTHMRN`, name `TESTPATIENT^ALPHA`. The gateway builds the FHIR id `pat-SYNTHMRN-SYN000123` from PID-3 `SYN000123^^^SYNTHMRN^MR`.
- Times are UTC: DICOM `TimezoneOffsetFromUTC` `+0000`, ORM timestamps `YYYYMMDDHHMMSS+0000`.
- Orthanc: image `jodogne/orthanc-plugins:1.12.4`, config `orthanc.json`, DICOMweb root `/dicom-web/`, port 8042, no auth.
- The gateway takes the order at `POST <gateway>/hl7/orm`.

## Studies

| Accession | Patient | Modality | Procedure (LOINC) | Series x instances |
|---|---|---|---|---|
| `ACC7001` | `SYN000123` | CR | XR Chest 2 Views (`36643-5`) | 2 x 1 (PA, LAT) |
| `ACC7002` | `SYN000123` | CT | CT Head WO contrast (`30799-1`) | 1 x 3 |
| `ACC7003` | `SYN000007` | CT | CT Head WO contrast (`30799-1`) | 1 x 3 |

UIDs are derived from the accession (`2.25.` plus a UUIDv5 integer), so seeding again stores the same instances.

## Commands

```
pip install -r requirements.txt
python -m pytest -q                      # unit tests, no network
python -m synthimaging seed --orthanc http://localhost:8042 [--gateway http://localhost:8080] [--wait 60]
```

`seed` waits for Orthanc (and the gateway's `/health`), stores each study, checks it with QIDO-RS, then posts the matching ORM to the gateway, always after the study is stored. It prints `accession study-uid instances` per study and exits 1 with a message on any error.

The integration test runs against a real Orthanc when `ORTHANC_URL` is set (CI starts one in Docker):

```
docker run -d --name orthanc -p 8042:8042 -v "$PWD/orthanc.json:/etc/orthanc/orthanc.json:ro" jodogne/orthanc-plugins:1.12.4
ORTHANC_URL=http://localhost:8042 python -m pytest -q tests/test_orthanc_integration.py
```

## In compose

`docker compose up` starts `orthanc`, `gateway`, `admin-panel` and the one-shot `imaging-seed`, which stores 3 synthetic studies, posts their orders to the gateway and exits. Orthanc is at `http://localhost:8042`.

```
curl -fsS "http://localhost:8080/fhir/ImagingStudy?patient=pat-SYNTHMRN-SYN000123" -o imagingstudy.json
grep -q '"ACC7001"' imagingstudy.json && grep -q '"ACC7002"' imagingstudy.json
```

The panel lists the same studies at `http://localhost:8000/patients/pat-SYNTHMRN-SYN000123`. The `compose` job in `.github/workflows/imaging.yml` runs the seed and the curl above.

## Live check

Run on 2026-12-01 against `jodogne/orthanc-plugins:1.12.4`, from `imaging/`:

```
docker run -d --name orthanc-imaging-check -p 8042:8042 -v "$PWD/orthanc.json:/etc/orthanc/orthanc.json:ro" jodogne/orthanc-plugins:1.12.4
ORTHANC_URL=http://localhost:8042 python -m pytest -q tests/test_orthanc_integration.py
```

Result: `1 passed`. `python -m synthimaging seed --orthanc http://localhost:8042 --wait 30` stored three studies (`ACC7001` 2 instances, `ACC7002` 3, `ACC7003` 3), and a second run printed the same three lines.

Orthanc leaves `00081030` StudyDescription out of a study-level QIDO-RS answer unless the request carries `includefield=00081030`, so `qido_studies` always sends it. Every other tag in the table below came back without a follow-up call.

## QIDO-RS tags the gateway reads

| Level | Tag | Name |
|---|---|---|
| Study | `0020000D` | StudyInstanceUID |
| Study | `00100020` | PatientID |
| Study | `00080050` | AccessionNumber |
| Study | `00080020` | StudyDate |
| Study | `00080030` | StudyTime |
| Study | `00081030` | StudyDescription |
| Study | `00080061` | ModalitiesInStudy |
| Study | `00201206` | NumberOfStudyRelatedSeries |
| Study | `00201208` | NumberOfStudyRelatedInstances |
| Study (optional) | `00100021` | IssuerOfPatientID |
| Series | `0020000E` | SeriesInstanceUID |
| Series | `00080060` | Modality |
| Series | `00200011` | SeriesNumber |
| Series | `0008103E` | SeriesDescription |
| Series | `00201209` | NumberOfSeriesRelatedInstances |
