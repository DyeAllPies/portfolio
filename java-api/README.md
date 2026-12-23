# Lab results API (Java, Spring Boot, PostgreSQL)

A REST API over a small relational model of the lab scenario: patients, analytes (LOINC-coded tests with a reference range) and lab results. It is the SQL-and-JPA counterpart of the gateway: the same analytes (hemoglobin 718-7, platelets 777-3, glucose 2345-7, leukocytes 6690-2) and the same L/N/H flags, held in PostgreSQL instead of FHIR resources.

> **All data here is synthetic.** The five patients (`SYNTHMRN-...`, family name `TESTPATIENT`) and their 40 results are made up and seeded by a Flyway migration.

## Stack

Java 21, Spring Boot 3.5 (Spring MVC, Spring Data JPA with Hibernate, Bean Validation, Actuator health), PostgreSQL 16, Flyway, JUnit 5 with Mockito and `@WebMvcTest`, Testcontainers, Maven, Docker. Java packages are under `dev.dyeallpies.labapi`.

## Model

```mermaid
erDiagram
    patient ||--o{ lab_result : has
    analyte ||--o{ lab_result : measures
    patient { bigint id PK
        varchar mrn UK
        varchar family_name
        varchar given_name
        date birth_date }
    analyte { bigint id PK
        varchar loinc_code UK
        varchar name
        varchar unit
        numeric ref_low
        numeric ref_high }
    lab_result { bigint id PK
        bigint patient_id FK
        bigint analyte_id FK
        numeric value
        char flag
        timestamptz observed_at }
```

Flyway owns the schema (`src/main/resources/db/migration`): `V1__schema.sql` creates it, `V2__sample_data.sql` seeds it. Hibernate runs with `ddl-auto=validate`, so it only checks that the entities match what Flyway built. The `flag` column is `char(1)` (`L`, `N`, `H`, enforced by a `CHECK`); the entity maps it with `@JdbcTypeCode(SqlTypes.CHAR)` so that validation accepts it.

**The server computes the flag** when a result is created: `L` below the analyte's `ref_low`, `H` above `ref_high`, otherwise `N`. A null bound is unbounded and a value on a bound is `N`. The rule is the pure method `FlagClassifier.classify(value, low, high)`.

## Endpoints

All JSON, under `/api`.

| Method and path | What it does |
|---|---|
| `GET /patients`, `GET /patients/{id}` | list, read |
| `POST /patients`, `PUT /patients/{id}` | create (201 with `Location`), replace |
| `DELETE /patients/{id}` | 204; 409 if the patient has results |
| `GET /analytes`, `GET /analytes/{id}`, `POST /analytes` | list, read, create |
| `POST /patients/{id}/results` | add a result `{loinc, value, observedAt}`; the flag is computed |
| `GET /patients/{id}/results?loinc=&page=&size=` | paged history, newest first, joined to the analyte |
| `DELETE /results/{id}` | 204 |
| `GET /analytes/abnormal-rates?from=&to=&minResults=` | abnormal share per analyte over a window (SQL below) |
| `GET /patients/{id}/latest` | the newest result of each analyte the patient has (SQL below) |
| `GET /actuator/health` | liveness |

Errors are RFC 7807 `application/problem+json`: 400 for a failed validation (an `errors` list of `field` and `message`) or `from` not before `to` (a malformed body or parameter gets Spring's default 400 problem response, which no test here covers); 404 for an unknown id; 409 for a duplicate `mrn`, a duplicate `loinc`, or deleting a patient who still has results. Request rules: `mrn` matches `[A-Z0-9-]{4,32}`, names are not blank, `birthDate` is in the past, `value` and `observedAt` are required.

## The SQL

Both queries are Spring Data `@Query` native queries.

**Abnormal rate per analyte** (`AnalyteRepository.abnormalRates`): a JOIN, a GROUP BY and a HAVING that drops analytes with fewer than `minResults` results in the window.

```sql
SELECT a.loinc_code AS loinc, a.name AS name, count(*) AS results,
       count(*) FILTER (WHERE r.flag <> 'N') AS abnormal,
       round(CAST(count(*) FILTER (WHERE r.flag <> 'N') AS numeric) / count(*), 4) AS rate
FROM lab_result r JOIN analyte a ON a.id = r.analyte_id
WHERE r.observed_at >= :fromTs AND r.observed_at < :toTs
GROUP BY a.id, a.loinc_code, a.name
HAVING count(*) >= :minResults
ORDER BY rate DESC, a.loinc_code
```

**Latest result per patient and analyte** (`LabResultRepository.latestPerAnalyte`): `DISTINCT ON` keeps the first row of each `analyte_id`, and the `ORDER BY` makes that first row the newest.

```sql
SELECT DISTINCT ON (analyte_id) r.id AS id, a.loinc_code AS loinc, a.name AS analyte,
       r.value AS value, a.unit AS unit, r.flag AS flag, r.observed_at AS observed
FROM lab_result r JOIN analyte a ON a.id = r.analyte_id
WHERE r.patient_id = :patientId
ORDER BY analyte_id, observed_at DESC
```

**Indexes** (both in `V1__schema.sql`; the integration tests check that both exist):

```sql
CREATE INDEX idx_lab_result_analyte_flag ON lab_result (analyte_id, flag);
CREATE INDEX idx_lab_result_patient_analyte_observed ON lab_result (patient_id, analyte_id, observed_at DESC);
```

- `(analyte_id, flag)` serves the abnormal-rate aggregate, which groups by analyte and counts by flag.
- `(patient_id, analyte_id, observed_at DESC)` serves `/latest`, which wants the newest row per analyte for one patient, and the per-patient history, which filters on the patient (and optionally the analyte) and reads newest first.

I did not run `EXPLAIN` or measure either index on a table of realistic size: the seed has 40 rows, where PostgreSQL would scan the table anyway. The justification is the shape of the queries, not a measured speed-up.

## Run it

```sh
docker compose -f java-api/compose.yaml up --build
```

This starts PostgreSQL 16 (demo credentials `lab` / `lab`, no published port) and the API on http://localhost:8084. Flyway migrates and seeds on first start.

```sh
curl -s localhost:8084/api/patients
curl -s "localhost:8084/api/analytes/abnormal-rates?from=2000-01-01T00:00:00Z&to=2100-01-01T00:00:00Z&minResults=1"
curl -s localhost:8084/api/patients/1/latest
```

Output of a run (reformatted by hand into one object per line; field values are as printed). `/api/analytes/abnormal-rates`:

```json
[{"loinc":"718-7","name":"Hemoglobin [Mass/volume] in Blood","results":12,"abnormal":6,"rate":0.5000},
 {"loinc":"2345-7","name":"Glucose [Mass/volume] in Serum or Plasma","results":10,"abnormal":4,"rate":0.4000},
 {"loinc":"777-3","name":"Platelets [#/volume] in Blood by Automated count","results":10,"abnormal":4,"rate":0.4000},
 {"loinc":"6690-2","name":"Leukocytes [#/volume] in Blood by Automated count","results":8,"abnormal":2,"rate":0.2500}]
```

`/api/patients/1/latest` (patient 1 has three hemoglobin results; the newest is returned):

```json
[{"id":7,"loinc":"718-7","analyte":"Hemoglobin [Mass/volume] in Blood","value":10.9,"unit":"g/dL","flag":"L","observedAt":"2026-11-30T12:00:00Z"},
 {"id":5,"loinc":"777-3","analyte":"Platelets [#/volume] in Blood by Automated count","value":452,"unit":"10*3/uL","flag":"H","observedAt":"2026-11-30T12:00:00Z"},
 {"id":3,"loinc":"2345-7","analyte":"Glucose [Mass/volume] in Serum or Plasma","value":98,"unit":"mg/dL","flag":"N","observedAt":"2026-11-30T12:00:00Z"},
 {"id":1,"loinc":"6690-2","analyte":"Leukocytes [#/volume] in Blood by Automated count","value":7.2,"unit":"10*3/uL","flag":"N","observedAt":"2026-11-30T12:00:00Z"}]
```

A `POST /api/patients` with `"mrn":"bad mrn"` answers `400`:

```json
{"type":"about:blank","title":"Validation failed","status":400,"detail":"Validation failed","instance":"/api/patients","errors":[{"message":"must match [A-Z0-9-]{4,32}","field":"mrn"}]}
```

and one with an `mrn` that exists answers `409`:

```json
{"type":"about:blank","title":"Conflict","status":409,"detail":"a patient with mrn SYNTHMRN-SYN000123 already exists","instance":"/api/patients"}
```

## Test it

```sh
cd java-api
mvn verify      # unit tests (surefire), then integration tests (failsafe)
mvn test        # unit tests only, no database needed
```

Without Maven installed, run it in the Maven image:

```sh
docker run --rm -v "$PWD:/src:ro" maven:3.9-eclipse-temurin-21 sh -c 'cp -r /src /work && cd /work && mvn -B verify'
```

- **Unit tests** (`*Test`): `FlagClassifierTest` (below, on each bound, inside, above, null bounds) and `ApiErrorsTest`, `@WebMvcTest` slices with the services mocked that check the 400 field list, 404, 409 and the `from`/`to` check. A run printed `Tests run: 10, Failures: 0, Errors: 0, Skipped: 0` for them.
- **Integration tests** (`*IT`, tagged `integration`): the whole application over a real PostgreSQL: Flyway migrates and the seed loads, both indexes exist, patient create/read/update/delete, duplicate `mrn` and `loinc` are 409, deleting a patient with results is 409, the abnormal-rate and latest-result queries return the numbers derived from the seed, paging and the `loinc` filter, and every stored flag equals the one `FlagClassifier` computes. A run against PostgreSQL 16 printed `Tests run: 12, Failures: 0, Errors: 0, Skipped: 0` for them.
- **The database** is a `postgres:16-alpine` Testcontainer, or the database named by `TEST_DATABASE_URL` (a JDBC URL, with `TEST_DATABASE_USER` and `TEST_DATABASE_PASSWORD`, default `lab` / `lab`) when that is set. With neither Docker nor the variable the integration tests are skipped; `REQUIRE_DB_TESTS=1` makes that a failure instead, and CI sets it. CI runs the integration tests against a `postgres:16-alpine` service container named by `TEST_DATABASE_URL`. The Testcontainer path needs a local Docker daemon (Testcontainers 1.21 negotiates the Docker API version, so Docker 29 works).
- **They never wipe a database they did not create.** The integration tests read the seed, create only patients whose `mrn` starts with `ITMRN-` and the analyte `99001-1` (their results dated 2030, outside the seed's window) and delete only those.

The Docker image build (`java-api/Dockerfile`, multi-stage, runs as a non-root user) skips the tests, since they need a database. CI is `.github/workflows/java-api.yml`: `mvn -B verify` against a PostgreSQL service container, and a `docker build` of the image.

## What is not built

- **No authentication or authorization.** Every endpoint is open; JWT and OAuth are out of scope for this module and nothing here claims them.
- No pagination on the patient and analyte lists, no update or delete for analytes, and no way to edit a result (delete and re-add it).
- The demo database credentials are local demo values; there is no secret handling beyond environment variables.
