# Portfolio: health-tech integration lab

A set of small, runnable modules built around one health-tech scenario: lab
results arrive from a laboratory system as **HL7 v2** messages and are served
as **FHIR R4** resources to the apps and analytics downstream.

> **All data in this repository is synthetic.** No message, patient, name or
> identifier comes from a real person or system.
> The exception is public de-identified datasets, each cited with its licence: `ml/imaging/` uses the Kermany paediatric chest X-ray set (CC BY 4.0), cited in [The ML module](#the-ml-module).

## Modules

| Module | Stack | Status |
|---|---|---|
| [`gateway/`](gateway/): HL7 v2 ORU^R01 → FHIR R4 gateway | C# / .NET 10, ASP.NET Core minimal API, Firely SDK, xUnit, Docker | ✅ |
| [`admin-panel/`](admin-panel/): clinic results panel over the FHIR API | PHP 8.4 / Laravel 13, Blade, PHPUnit, Docker | ✅ |
| [`engine/`](engine/): HL7 v2 over MLLP through an open-source Mirth-style engine into the gateway | Open Integration Engine (MPL 2.0), JavaScript channel, Node MLLP client, Docker Compose | ✅ |
| [`edge-agent/`](edge-agent/): on-site agent that forwards HL7 files and MLLP messages to the gateway over gRPC with mutual TLS, an all-ML-DSA-65 certificate chain and post-quantum key exchange | C# / .NET 10, gRPC, mutual TLS, ML-DSA-65 (FIPS 204) chain, ML-KEM-768 hybrid key exchange (X25519MLKEM768), xUnit, Docker | ✅ |
| [`lab-sim/`](lab-sim/): synthetic lab instrument on the LAN side that sends ORU^R01 over MLLP and drops HL7 files at the agent, reporting throughput and p50/p95 latency | Go, MLLP, concurrent I/O load generator, Docker | ✅ |
| Cloud deploy of the gateway | AWS Lambda, API Gateway, DynamoDB, S3, Terraform, GitHub Actions (OIDC) | workflows written, LocalStack run passed, live run pending |
| Cloud deploy on Google Cloud | Cloud Run, GHCR, Artifact Registry remote repository, workload identity federation, spot Compute Engine VM, GitHub Actions | workflows written, live run pending |
| [`azure-functions/`](azure-functions/): patient result summary and analyte trend API over the gateway's FHIR results, as an HTTP-triggered function app | Azure Functions v4, Node 22, TypeScript, Jest, Docker | unit tests and the Functions host in Docker passed locally; no live Azure deploy |
| [`analytics/`](analytics/): results report on turnaround and abnormal rates | Power BI (DAX, TMDL/PBIR project), Python check of every measure; GA4 wiring built, live reports pending | ✅ Power BI |
| [`lakehouse/`](lakehouse/): bronze, silver and gold tables over the synthetic lab results, with incremental loads and a quarantine | PySpark 4.1, Delta Lake 4.3, pytest, Docker | ✅ |
| [`geo/`](geo/): which municipalities of São Paulo state lie far from a synthetic lab collection point, with a spatial join, projected distances and a map | GeoPandas, Shapely, pyproj, Matplotlib, Jupyter, pytest, Docker | ✅ |
| [`billing/`](billing/): TISS SP/SADT guides with TUSS codes for the lab orders, validated against the ANS XSD | C# / .NET 8, System.Xml.Schema, xUnit | ✅ |
| [`assistant/`](assistant/): results assistant with checked citations | Python, LangChain, MCP tools, pgvector, Ollama (llama3.2 3B, nomic-embed-text), Claude API (optional), pytest + evaluation set | ✅ |
| [`mcp/`](mcp/): MCP server over the FHIR API (patients, results, flag meanings) | Python, MCP SDK (FastMCP), stdio and streamable HTTP, pytest with the in-memory client | ✅ |
| [`web/`](web/): Vue 3 results view over the gateway's GraphQL endpoint | Vue 3, TypeScript, Vite, Vitest, Playwright (11 specs), nginx, Docker | ✅ |
| [`angular/`](angular/): Angular results view over the gateway's FHIR REST API | Angular 22, standalone components, signals, TypeScript, Vitest, Playwright, nginx, Docker | ✅ |
| [`nextjs/`](nextjs/): Next.js results view over the gateway's FHIR REST API, rendered on the server | Next.js 16, App Router, server components, TypeScript, Vitest, Playwright, standalone Docker image | ✅ |
| [`portal/`](portal/): patient portal with passkey sign-in, consent, access log and data export over the gateway's FHIR API (API in `portal/server`, React client in `portal/web`) | TypeScript, Express 5, SimpleWebAuthn (passkeys), React, Vitest, Playwright with a virtual authenticator, nginx, Docker | ✅ |
| [`imaging/`](imaging/): synthetic DICOM into an Orthanc PACS, mapped to FHIR ImagingStudy | Python, pydicom, Orthanc, DICOMweb STOW-RS/QIDO-RS, FHIR ImagingStudy, HL7 ORM^O01, Docker | ✅ |
| [`ml/turnaround/`](ml/turnaround/): turnaround-risk model, logistic regression vs XGBoost under grouped CV, SHAP, served by FastAPI | Python, scikit-learn, XGBoost, SHAP, FastAPI, pytest, Docker | ✅ |
| [`ml/imaging/`](ml/imaging/): chest X-ray classifier on the public Kermany set, reports as FHIR DiagnosticReport | Python, TensorFlow, pytest | ✅ |
| [`ml/report/`](ml/report/): statistics report on turnaround | R, Quarto, testthat | ✅ |
| [`c-parser/`](c-parser/): allocation-free HL7 v2 parser, benchmarked against the C# one | C99, Make, ASan/UBSan | ✅ |
| [`rust-hl7/`](rust-hl7/): HL7 v2 ORU^R01 validator in Rust, held to the gateway's by a shared fixture table, compiled to WebAssembly for the panel's upload check | Rust, wasm-bindgen, wasm-pack, cargo test, clippy, Node test runner | ✅ |
| [`graph/`](graph/): Neo4j graph of patients, orders, results and analytes, projected from the gateway and queried with Cypher | Python, Neo4j 5, Cypher, neo4j driver, pytest against a real Neo4j, Docker Compose | ✅ |
| [`java-api/`](java-api/): lab results REST API with JPA and PostgreSQL | Java 21, Spring Boot 3.5, Spring Data JPA, Hibernate, PostgreSQL 16, Flyway, JUnit 5, Testcontainers, Maven, Docker | ✅ |
| [`jenkins/`](jenkins/): Jenkins pipeline (build, test, coverage report) over `billing/` and `java-api/`, on a local Jenkins in Docker | Jenkins LTS, declarative Jenkinsfile, JCasC, Docker Compose, .NET 8, Maven, JaCoCo | ✅ |

## The gateway

`POST /hl7/oru` takes one ER7-encoded (pipe-delimited) ORU^R01 lab message:

1. **Parses** it with the encoding characters the message declares in MSH,
   any line terminator, and HL7 escape sequences resolved.
2. **Validates** the ORU^R01 structure (MSH-9/10/12, PID-3, OBR before OBX,
   value types, numeric values, result status). On failure it returns
   **422** with a FHIR `OperationOutcome` naming each field, or an HL7
   **ACK AE/AR** with one `ERR` segment per issue when the caller sends
   `Accept: x-application/hl7-v2+er7`.
3. **Maps** it to a FHIR R4 `Bundle`:
   - `PID` → `Patient`: identifier, name, birth date, gender.
   - `OBR`/`SPM` → `Specimen`: type (HL7 table 0487), accession, collection time.
   - each `OBX` → `Observation`: **LOINC** code; `NM` values as **UCUM**
     `Quantity`, plus `ST` and `CWE` values; reference range, abnormal flag
     → v3 `ObservationInterpretation`, result status, effective time with
     its timezone offset.
   - Resource ids are derived from the message, so re-sending a message is
     idempotent.
4. **Stores** the resources and serves `GET /fhir/{type}/{id}` and
   `GET /fhir/{type}?patient=<id>` as a FHIR `searchset`.

### Run it

```sh
cd gateway
docker build -t lab-gateway .          # runs the test suite during the build
docker run --rm -p 8080:8080 lab-gateway

curl -X POST --data-binary @samples/oru_r01_cbc_glucose.hl7 \
     -H "Content-Type: x-application/hl7-v2+er7" http://localhost:8080/hl7/oru
curl "http://localhost:8080/fhir/Observation?patient=pat-SYNTHMRN-SYN000123"
```

Or with the .NET 10 SDK: `dotnet test` and `dotnet run --project src/LabGateway`.

### Tests

48 xUnit tests cover the parser (encodings, escapes, repetitions, malformed
input), the validator (one case per rule), the ACK, the mapping (every field
above, timestamps and offsets, determinism, a FHIR JSON round trip) and the
HTTP API in process (`WebApplicationFactory`).

### Where results are stored

By default the gateway keeps FHIR resources in memory, so they are lost on
restart. With `Storage__Backend=mongodb` and `Storage__MongoUrl` (optionally
`Storage__MongoDatabase`, default `labgateway`) it keeps each FHIR resource in
the collection `resources` (`_id` is `Type/id`, a `json` field holds the FHIR
JSON) and every posted HL7 message verbatim in `raw_messages`.
`Storage__Backend=dynamodb` with `Storage__RawBucket` is the AWS path (see
`infra/aws/README.md`).

`docker compose up --build gateway` runs the gateway on Mongo, and
`docker compose exec mongo mongosh -u labgateway -p labgateway --authenticationDatabase admin labgateway --eval "db.raw_messages.countDocuments()"`
shows the stored message. The Mongo tests need Docker (Testcontainers) or
`MONGO_TEST_URL`, and are skipped without either unless `REQUIRE_MONGO_TESTS=1`.
All data is synthetic; the compose credentials are local demo values.

## Post-quantum TLS on the edge hop

Lab results stay sensitive for decades, so traffic recorded today could be decrypted once a large quantum computer exists ("harvest now, decrypt later"). The hop that crosses an untrusted network is the edge agent's gRPC stream to the gateway's mutual-TLS ingest port (`Ingest:Grpc:*`, port 5001 in `compose.yaml`). The key exchange on that hop is post-quantum. The agent's `-pq` flag (env `EDGE_AGENT_PQ`, default `preferred`) sets the mode:

- `preferred`: TLS 1.3; offers the hybrid group `X25519MLKEM768` (ML-KEM-768, FIPS 203, combined with X25519) and falls back to `X25519`.
- `required`: TLS 1.3; offers only `X25519MLKEM768`, so a gateway without it refuses the handshake.
- `off`: TLS 1.2 or later, groups `X25519:secp256r1:secp384r1`, no hybrid group.

The groups are pinned through OpenSSL config files shipped with the agent (`edge-agent/EdgeAgent/openssl/pq-*.cnf`); every flag also reads `EDGE_AGENT_<NAME>`. .NET reports no negotiated group, so each handshake logs the group the config pinned, for example `tls handshake ... pq=required groups_offered=X25519MLKEM768 server_cert_sig=ML-DSA-65`. The proof of the negotiated group is the refusal of every other group, plus `openssl s_client` in the compose test.

Kestrel takes its groups from the system OpenSSL. The gateway's runtime image is `mcr.microsoft.com/dotnet/aspnet:10.0-alpine3.22` (OpenSSL 3.5.5), because Debian 12's OpenSSL 3.0 has no ML-KEM group. The build stage stays on the Debian SDK, because the `protoc` from Grpc.Tools does not run on musl.

The agent image is `dotnet/runtime:10.0-alpine3.22`, built on the Alpine SDK image with the distribution's `protoc` and `grpc-plugins`, because the `protoc` from Grpc.Tools does not run on musl.

Measured on the compose stack (2026-12-16): the agent with `required` against the new image negotiated `X25519MLKEM768` and the message was acknowledged `AA`; `required` against the old Debian image failed the handshake; `preferred` against the old image fell back to `X25519` and delivered.

The compose PKI (`edge-pki`, `edge-agent devcerts -out /certs`) issues an all-ML-DSA-65 chain: the CA, gateway and agent certificates are ML-DSA-65 (FIPS 204). It is a throwaway dev PKI built with .NET `CertificateRequest` over `MLDsa`. The agent is .NET because Go 1.27's `crypto/tls` leaves ML-DSA out of `signature_algorithms_cert` (go.dev/issue/82536), so OpenSSL refused an all-ML-DSA chain from a Go client (`no suitable signature algorithm`); .NET 10 on OpenSSL 3.5 completes it. A compose volume `edge-certs` that already holds ECDSA files keeps them, so run `docker compose down -v` once.

Measured (2026-12-16, a throwaway .NET 10 proof against the gateway on `aspnet:10.0-alpine3.22`, since removed; OpenSSL pinned to `Groups = X25519MLKEM768` on both sides): the .NET gRPC client completed mutual TLS (`alpn=h2`) and got reply `AA`; `openssl s_client` read `Peer signature type: mldsa65` and `Negotiated TLS1.3 group: X25519MLKEM768`; the CA and both leaves showed `Signature Algorithm: ML-DSA-65` and `openssl verify` passed for both leaves; an X25519-only client got alert 40 (handshake failure).

Measured on the compose stack (2026-12-16): the agent logged `pq=required groups_offered=X25519MLKEM768 server_cert_sig=ML-DSA-65`; `EDGE_COMPOSE_TEST=1 node --test edge-agent/test/compose.test.mjs` passed, asserting that line, `Negotiated TLS1.3 group: X25519MLKEM768`, `Peer signature type: mldsa65`, `Verification: OK` and `Signature Algorithm: ML-DSA-65` on the CA and both leaves; `docker compose --profile lab-sim run --rm lab-sim` sent 100 MLLP messages and dropped 100 files with 0 failed, the agent logged 200 `AA`, and the gateway's Observation search returned a total of 400. Not measured: Schannel on Windows, the gateway's own tests with ML-DSA certificates.

## The lab simulator

`lab-sim/` is a Go program that plays the lab instrument on the LAN side of the agent. It sends synthetic ORU^R01 messages over MLLP (open-loop pacing; `-rate`, `-count`, `-conns`) and drops `.hl7` files into the agent's watch folder (written as `.tmp`, then renamed). It prints throughput and p50/p95/max latency, and `-json` prints one JSON object per mode. There is no TLS, because this hop never crosses the trust boundary, so the post-quantum requirement does not apply. Go stays here for concurrent I/O tooling.

Run `docker compose up --build edge-agent`, then `docker compose --profile lab-sim run --rm lab-sim` (compose runs `-mllp edge-agent:2575 -drop /drop -rate 20 -count 100`). Tests: `cd lab-sim && go test ./...` (CI `lab-sim.yml`: gofmt, vet, test). The agent moves a dropped file 1-3 s after it lands, so drop-mode latency is that long.

## The engine

`engine/` puts an integration engine in front of the gateway. It is the Open Integration Engine, a community fork of Mirth Connect 4.5.2 under the Mozilla Public License 2.0 (Mirth Connect 4.6 and later is not used). One channel listens for HL7 v2 over MLLP, keeps ORU messages, normalizes OBX units to UCUM and posts to `/hl7/oru`. The gateway's ACK returns to the sender over MLLP, and a rejected message shows as Errored in the engine's Administrator.

```sh
docker compose up --build
node engine/mllp-client.mjs engine/samples/oru_nonucum_units.hl7    # AA
```

The login is the engine's demo default: it is for local use only. See [`engine/README.md`](engine/README.md).

## The web client

`web/` is a Vue 3 + TypeScript client for the gateway's GraphQL endpoint (`POST /graphql`): the queries `patients`, `patient(id)` and `observations(patientId, abnormalOnly)` feed a patient list and a results page.

The Playwright suite has 11 specs against the compose stack (list, open results, abnormal flag, family filter, error states), in `web/e2e/smoke.spec.ts` and `web/e2e/flows.spec.ts`, run in CI by `web.yml`. The error-state specs simulate the gateway being down by routing `/graphql` to a 502, an abort and a GraphQL error. The data is synthetic.

```sh
docker compose up --build gateway web    # then open http://localhost:8081
cd web && npm test                       # Vitest
cd web && npm run e2e                    # Playwright, against the running stack
```

The data is synthetic.

## The Angular client

`angular/` shows the same views as `web/` (a patient list and a patient's results with abnormal ones highlighted), read through the gateway's FHIR REST API instead of GraphQL: `GET /fhir/Patient`, `GET /fhir/Patient/{id}` and `GET /fhir/Observation?patient=`. It is a second client pattern beside the Vue one. The family filter and "abnormal only" are client-side, because the gateway's FHIR search returns the whole searchset with no paging. Angular CLI 22 needs Node 22.22.3 or newer.

```sh
docker compose up --build gateway angular    # then open http://localhost:8082
cd angular && npm test                       # Vitest
cd angular && npm run e2e                    # Playwright, against the running stack
```

The data is synthetic.

## The Next.js client

`nextjs/` shows the same patient list and results as `web/` and `angular/` (abnormal results marked in colour and in text), without their family filter and "Abnormal only" box. The main difference: React server components fetch from the gateway's FHIR REST API and send the browser a rendered page, so the browser never calls the gateway. Loading, error and not-found states are separate App Router files. The server reads `GATEWAY_URL` at run time (default `http://localhost:8080`), so one image works against any gateway.

```sh
docker compose up --build gateway nextjs    # then open http://localhost:8085
cd nextjs && npm test                       # Vitest
cd nextjs && npm run e2e                    # Playwright, against the running stack
```

The data is synthetic.

## The clinic panel

A Laravel app that a clinic would use on top of the gateway:

- **Patients** lists every patient the gateway holds (FHIR `Patient` search).
- **A patient's page** shows their lab results from a FHIR `Observation`
  search: LOINC code, value with unit, reference range, flag and status.
  Results outside the range are highlighted and counted. It also lists the
  patient's imaging studies (FHIR `ImagingStudy`) and says so if the PACS is down.
- **Send HL7 message** posts an ER7 message to the gateway. Each issue the
  gateway rejects comes back as one line, and an accepted message goes
  straight to its patient.
- **Turnaround risk** is a form for care unit, panel and collection time. It
  calls the served turnaround model and shows its risk, the SHAP contributions
  behind it and the model's own note. It is model output on synthetic data, not
  a decision. If the model is down, the page says so.
- **Analytics (GA4)** is off unless `GA4_MEASUREMENT_ID` is set: then a consent
  banner gates three events and the upload form's A/B layout (see below).
- If the gateway is down, the panel says so instead of failing.

`app/Services/FhirClient.php` is the only code that reads FHIR JSON. The
feature tests fake the gateway with **responses captured from the real
gateway container**, so they check the panel against the gateway's actual
contract.

### Analytics (GA4)

With `GA4_MEASUREMENT_ID` set, the panel shows a consent banner and can send
page views and three events to GA4: `message_uploaded`, `upload_rejected` and
`patient_opened`. None carries patient data. Nothing is sent, and Google's tag
is not even loaded, until the visitor accepts; with no id the panel renders as
before. The upload form has an A/B layout switch (A: Send below the message,
B: Send above it), assigned 50/50 and kept in the browser once consent is
given. The funnel is `/` -> patient opened -> `/upload` -> `message_uploaded`.
Every record shown is synthetic.

Only the wiring is built. The GA4 property, DebugView, the funnel report, the
A/B result and a screenshot wait for a hosted demo, and none exists yet, so no
number was measured. Tests: 16 node cases for the wrapper (events queued, not
sent, without consent; run `node --test tests/js/analytics.test.mjs` in
`admin-panel/`) and 8 PHPUnit cases for the Blade and controller side.

### Run both together

```sh
docker compose up --build
# gateway on http://localhost:8080, panel on http://localhost:8000
```

The compose demo runs the panel on MySQL 8 (service `mysql`, database `clinic`, user and password `clinic`: local demo credentials). Migrations run when the panel container starts, and sessions are kept in MySQL. The standalone image and the Cloud Run deploy stay on SQLite. The PHPUnit suite runs on SQLite and, in the `admin-panel` workflow's `test-mysql` job, on MySQL 8. Synthetic data only.

## Google Cloud deploy

Workflows that publish the stack's images to GHCR, deploy the gateway and the clinic panel to Cloud Run, and run all four Playwright suites against the published images on a short-lived spot VM.

**Status: the workflows and the script are written and the stubbed-gcloud test passes, but none of it has run against a Google Cloud project yet.** There is no live URL, no measured cost and no e2e result, and nothing here is a free-tier guarantee. All data is synthetic and the two Cloud Run URLs are public (`--allow-unauthenticated`), so they hold nothing real.

- **`images`** (`.github/workflows/images.yml`): on a `v*` tag push or a manual run, builds thirteen images (`lab-gateway`, `lab-admin-panel`, `lab-web`, `lab-portal-api`, `lab-portal-web`, `lab-mcp`, `lab-ml`, `lab-imaging`, `lab-edge-agent`, `lab-angular`, `lab-nextjs`, `lab-graph`, `lab-sim`) and pushes them to `ghcr.io/<owner>/<image>`. A tag build is tagged with the git tag and `sha-<7 chars>`; a manual run gets `sha-<7 chars>` only.
- **`cloud-run`** (`.github/workflows/cloud-run.yml`): runs after `images` succeeds on a `v*` tag push, or by hand with an optional `tag` input (a manual run without a tag fails) and a `teardown` box. It signs in through workload identity federation, so no key is stored. It deploys `lab-gateway` (port 8080) and `lab-panel` (the admin panel image, port 8000, `GATEWAY_URL` set to the gateway's URL), both with `--min-instances 0 --max-instances 1` and the label `owner=lab-cloud`. Cloud Run cannot pull from ghcr.io, so the images are read through an Artifact Registry remote repository. It then posts `gateway/samples/oru_r01_cbc_glucose.hl7` to the gateway's `/hl7/oru`, fetches the panel's `/`, and prints both URLs in the job summary. Every job is skipped while `GCP_PROJECT_ID` is empty.
- **`gcp-e2e`** (`.github/workflows/gcp-e2e.yml`): manual only, with a required `tag` (a `v*` or `sha-<hex>` tag that `images` pushed). It refuses to start if anything labelled `owner=lab-e2e` exists, creates a spot `e2-standard-4` VM with no service account and project ssh keys blocked, and copies up the source archive and the run's own `GITHUB_TOKEN`. `tools/gcp-e2e-vm.sh` on the VM installs Docker, pulls the images, starts the stack with `compose.ghcr.yaml`, waits for the gateway, the web client, the Angular client, the Next.js client and the portal API, runs the four suites `web`, `portal/e2e`, `angular` and `nextjs`, and leaves a reports archive that the workflow uploads as the `gcp-e2e-reports` artifact. Always, it then deletes what is labelled `owner=lab-e2e` and lists again, which must be empty; the job fails when the e2e run failed.
- **`tools/gcp-resources.sh`**: `<list|delete> --project <id> --owner <label value> [--region <r>] [--yes] [--expect-none]` lists Compute Engine instances and Cloud Run services by the label `owner=<value>`, never by name. `delete` without `--yes` only prints what it would run. Exit 3 means resources were found (`--expect-none`) or left after a delete; exit 4 means a gcloud listing failed, so an error is never read as "nothing left". `bash tools/gcp-resources.test.sh` runs it against a stub gcloud. The `gcp-tools` workflow runs that test and a `bash -n` syntax check of the three scripts on every push or pull request that touches them.

To run the published images locally, set the owner (lower case) and a tag that `images` pushed:

```sh
IMAGE_OWNER=<owner> IMAGE_TAG=<tag> docker compose -f compose.yaml -f compose.ghcr.yaml pull
IMAGE_OWNER=<owner> IMAGE_TAG=<tag> docker compose -f compose.yaml -f compose.ghcr.yaml up -d --no-build
```

### Repository variables

| Name | Read by | Meaning | Required |
|---|---|---|---|
| `GCP_PROJECT_ID` | `cloud-run`, `gcp-e2e` | `<project-id>`; while it is empty every `cloud-run` and `gcp-e2e` job is skipped | yes |
| `GCP_WIF_PROVIDER` | `cloud-run`, `gcp-e2e` | the provider's full name, `projects/<project-number>/locations/global/workloadIdentityPools/<pool>/providers/<provider>` | yes |
| `GCP_DEPLOY_SA` | `cloud-run` | the deploy account, `<name>@<project-id>.iam.gserviceaccount.com` | yes, for `cloud-run` |
| `GCP_AR_GHCR_REPO` | `cloud-run` | the remote repository's path, `<region>-docker.pkg.dev/<project-id>/<repository>`; images are read from `<GCP_AR_GHCR_REPO>/<owner>/lab-gateway:<tag>` | yes, for `cloud-run` |
| `GCP_REGION` | `cloud-run` | the Cloud Run region | no, default `us-central1` |
| `GCP_E2E_SA` | `gcp-e2e` | the e2e account, `<name>@<project-id>.iam.gserviceaccount.com` | yes, for `gcp-e2e` |
| `GCP_ZONE` | `gcp-e2e` | the VM's zone | no, default `us-central1-a` |

### One-time owner steps

1. Create a project and enable the Cloud Run, Compute Engine, Artifact Registry, IAM, IAM Credentials and Security Token Service (used by workload identity federation) APIs, plus Secret Manager if step 5 needs it.
2. Create a billing budget with an alert on that project.
3. Create a workload identity pool and a GitHub OIDC provider (issuer `https://token.actions.githubusercontent.com`) with the attribute condition `assertion.repository == '<owner>/<repo>'`, so only this repository can use it.
4. Create two service accounts and let this repository impersonate each: grant `roles/iam.workloadIdentityUser` on the account to the pool's `attribute.repository` principal. The deploy account needs `roles/run.admin` and `roles/iam.serviceAccountUser` on the runtime service account its services run as; only if the remote repository lives in another project than the services, the Cloud Run service agent also needs `roles/artifactregistry.reader` on it. The e2e account needs `roles/compute.instanceAdmin.v1` and `roles/run.viewer` (`tools/gcp-resources.sh` lists Cloud Run services too, so without it the listing fails with exit 4), and the project's default network must allow ssh from the runner.
5. Create the Artifact Registry Docker remote repository whose upstream is `https://ghcr.io`; Google's remote-repository documentation has the exact command. If the GHCR packages stay private, store a GitHub token with `read:packages` in a Secret Manager secret and set it as the repository's upstream credential; otherwise make the packages public.
6. Set the variables above in the repository's Actions settings.

These roles are what the workflows' gcloud calls need, read from the workflows and not yet tried against a project, so a missing permission is likely to show on the first run.

### Deploy, tear down, e2e

- **Deploy:** push a `v*` tag (`images` runs, then `cloud-run`), or run `cloud-run` by hand with an existing image tag.
- **Tear down:** run `cloud-run` with `teardown` ticked, or, from a shell with gcloud signed in, `bash tools/gcp-resources.sh list --project <project-id> --owner lab-cloud` and `bash tools/gcp-resources.sh delete --yes --project <project-id> --owner lab-cloud` (and the same with `--owner lab-e2e`); `delete` without `--yes` only prints what it would run.
- **e2e:** run `gcp-e2e` with a tag that `images` pushed. It deletes its VM at the end and fails if anything labelled `owner=lab-e2e` remains.

The budget alert in step 2 is the cost guard. The VM's `--max-run-duration 2h` with `--instance-termination-action DELETE` is a second guard.

## Azure Functions

`azure-functions/` is a TypeScript function app (v4 programming model) that reads the gateway's FHIR Observations and adds what the raw searchset does not carry: a summary, a change since the previous result and a trend.

- `GET /api/health`: 200 when the gateway's `/health` answers, else 503.
- `GET /api/patients/{patientId}/summary`: the latest and previous result per analyte with the delta and its direction, and counts of results, analytes, abnormal and critical analytes.
- `GET /api/patients/{patientId}/trends/{loinc}`: the analyte's points, oldest first, with the last change.

Cancelled and entered-in-error observations are not counted; an entered-in-error one also retracts the other results of its LOINC code and effective time, except a corrected or amended one, and a corrected or amended result replaces the others of its LOINC code and effective time. Among several corrections of one code at one time, the last by id is kept, because the FHIR resources carry no issue time. Errors are `{error:{code,message}}`: 400 for a bad patient id or LOINC code, 404 for no results, 502 for a gateway answer that is not a FHIR bundle, 503 for a gateway that cannot be reached.

```sh
cd azure-functions
npm ci
npm test
docker compose up -d --build   # API on http://127.0.0.1:17071, gateway on http://127.0.0.1:18080
npm run test:host
docker compose down -v
```

**The endpoints are anonymous and the data is synthetic: nothing real belongs there.**

### Azure deploy

The `azure-deploy` workflow is manual and signs in through GitHub OIDC, so no secret is stored. Its job is skipped while `AZURE_CLIENT_ID` is empty. Repository variables: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_FUNCTIONAPP_NAME`.

Owner steps: create a Linux Function App on Node 22; set its app setting `GATEWAY_URL` to the gateway's URL; add a federated credential for this repository to an identity that holds a role on the app; set the variables.

**Status:** typecheck, the Jest unit tests, the build, and the host test against the Functions host and the gateway in Docker ran locally. The `azure-functions` workflow runs on push and no CI result is claimed here. No live Azure deploy has been made.

## The results assistant

`assistant/` answers clinic staff's questions about one patient's results,
citing every fact. It uses LangChain, and by default a local model through
Ollama, so with the default no data leaves the machine.

- **Sources:** the patient's FHIR `Observation`s, from the gateway's
  search or a saved Bundle, and the sections of
  [`docs/lab-reference.md`](assistant/docs/lab-reference.md). Each source has a
  stable id, such as `Observation/MSG00001-1-1` or `lab-reference.md#platelets`.
- **Context:** all of the patient's results, which are few, plus the 3
  reference sections closest to the question. The notes sit in PostgreSQL +
  pgvector (`--store pgvector`, compose service `pgvector`); the in-memory
  store is the default and the test path.
- **Citations are checked, not trusted:** every `[S#]` label is matched
  to a source the model was actually given, and a made-up label is dropped
  and reported. An answer with no citation gets one repair turn. If the
  answer is not in the sources, the model must give a fixed refusal.
- **Agent mode (`--agent`):** instead of reading a saved Bundle, the assistant
  calls the tools of the [MCP server](mcp/) (`search_patients`, `get_results`,
  `explain_flag`) over stdio, or over HTTP with `--mcp-url`. It is a small
  tool-calling agent; citations are the same checked source ids. It needs the
  compose stack and the sample message loaded (all sample messages are synthetic).
- **Claude API backend (`--backend claude`, optional):** the question, the
  synthetic results and the reference sections go to the Claude API. Embeddings
  stay local, so Ollama is still needed.
  - *Credentials:* set `ANTHROPIC_API_KEY`, or sign in with `ant auth login`.
  - *Model:* `claude-opus-5-6` by default, `--model` picks another. `claude-opus-5-6`
    needs 30-day data retention on the account.
  - *Limits:* `--timeout` (seconds per request, default 120) and `--max-retries`
    (default 2; the SDK retries rate limits and server errors). A turn that ends
    in a refusal or at the token limit is reported as an error, not scored. An
    API error left after the retries, or a failed refresh of the sign-in, stops
    the run: `eval` writes the answers it has and marks the other questions as
    errors, or writes no file if it has none.
  - *Cost:* each run reports its tokens and model calls, and works out the cost
    call by call from the price table in
    [`labassist/backend.py`](assistant/labassist/backend.py) (source:
    [Claude API pricing](https://platform.claude.com/docs/en/about-claude/pricing),
    as of 2026-12-29). A model with no price there is reported as not priced.
  - *Status:* the hosted evaluation run is pending.

```sh
cd assistant && python -m venv .venv && .venv/Scripts/pip install -r requirements.txt
ollama pull llama3.2:3b && ollama pull nomic-embed-text
python -m labassist ask "Which results are outside their reference range?"
python -m labassist eval        # writes eval/results.md
python -m labassist eval --backend claude   # writes eval/results-claude.md
docker compose up -d pgvector
python -m labassist eval --store pgvector --out eval/results-v3-pgvector.md
python -m labassist eval --agent --store pgvector --mcp-url http://localhost:8090/mcp --out eval/results-v3-agent.md
ollama pull qwen2.5:7b
python -m labassist.judge eval/results-v3-agent-before-repair.run.json --judge qwen2.5:7b
python -m pytest -q             # model-free tests (fake LLM and embeddings)
```

**Evaluation:** 12 questions in [`eval/questions.jsonl`](assistant/eval/questions.jsonl),
10 answerable and 2 not (cholesterol and potassium were not ordered). Each
answer is checked for retrieval of the expected source, required facts,
citations, and correct refusal. Local run on an RTX 2060, temperature 0:

| Design | Retrieval | Facts | Citations | Refusals | Passed |
|---|---|---|---|---|---|
| v1: top-4 over results and notes together | 9/10 | 8/10 | 8/10 | 11/12 | **9/12** |
| v2: all results + top-3 notes, citation repair | 10/10 | 9/10 | 10/10 | 12/12 | **11/12** |
| v3: v2's design, reference sections on pgvector | 10/10 | 9/10 | 10/10 | 12/12 | **11/12** |
| v3 agent: tool calls to the MCP server, pgvector (before the repair fix) | 10/10 | 9/10 | 8/10 | 12/12 | **9/12** |
| v3 again, same host as the next row (MX350, `llama3.2:3b`) | 10/10 | 9/10 | 10/10 | 12/12 | **11/12** |
| v3 agent with the repair fix (MX350, `llama3.2:3b`) | 10/10 | 10/10 | 9/10 | 12/12 | **11/12** |

v1 failed the aggregate question ("which results are outside their range?")
because top-k retrieval cannot see every result at once. It also left one
answer uncited. The questions were not changed between runs. The one
remaining failure, q02, answers correctly ("below the reference range",
cited) but does not quote the range's lower bound, which the check
requires. Per-question answers are in [`eval/results.md`](assistant/eval/results.md)
and [`eval/results-v1-topk4.md`](assistant/eval/results-v1-topk4.md).

Moving the notes to pgvector changed nothing: the v3 run matches v2 question for
question ([`eval/results-v3-pgvector.md`](assistant/eval/results-v3-pgvector.md)).
The agent, run live against the compose stack, first scored 9/12: every
unanswerable question was refused and 9 of 10 facts held, but the 3B model cited the
wrong source on q03 (the platelet section, not the platelet result) and q09
(it took the status "final" for a flag code), and q02 failed as in v2. The repair
check missed q03 because it looked for the test name ("platelets") in the sentence
that states the value, and the answer said "platelet count"; it now also accepts the
value followed by its unit, and a second check catches a sentence that states the
patient's finding ("below the reference range") without citing the result. The repair
turn now carries the result rows, with their ids and ranges, and the prompt says a
result's status is not a flag code. The two later rows ran on this host (an MX350,
not the RTX 2060 above), the plain v3 pipeline and the fixed agent on the same
12 questions: both score 11/12. The v3 pipeline fails q02, as in v2; the agent now
passes q02, q03 and q09 and fails q04, where it cited a section id the reference
document does not have (`lab-reference.md#6690-2`). The two runs differ by one
question each way, so they are level, not ordered.

**LLM judge (`python -m labassist.judge`):** a second grader that reads a saved
eval run and reports where it agrees and disagrees with the rule checks. It asks
a model two things about each answer, one call each, and never shows it the rule
results:

- **faithful:** every factual statement in the answer is supported by the cited
  sources. A statement resting on a source that is not cited fails, an answer
  that states facts and cites nothing fails, and a plain refusal states no fact
  and passes.
- **answers:** the answer answers the question asked. A refusal passes only when
  the sources really do not contain the answer.

The judge model must differ from the answering model by name, and by weights
too where Ollama has both names installed locally.
Each eval run also writes a `.run.json` beside its markdown, which is the
judge's input. A malformed verdict is reported as an error, never as a pass.
The judge resolves cited ids from the bundled `data/` and `docs/`.

One live run is committed: the judge `qwen2.5:7b` graded `llama3.2:3b`'s answers
to the 12 questions, from an agent run before the repair fix
([report](assistant/eval/results-v3-agent-before-repair.judge.md)). No person has
reviewed its disagreements with the rule checks yet, so its figures are not
quoted here as a result. The rule checks stay the pass mark.

## The MCP server

`mcp/` exposes the gateway's FHIR API to MCP clients as three tools. All return
JSON, and all data is synthetic.

- `search_patients(query)`: the patients the gateway holds, filtered by name, MRN or id.
- `get_results(patient_id)`: a patient's lab results (`pat-x` or `Patient/pat-x`). Each row carries a `source` id (`Observation/<id>`) and a one-line `summary`.
- `explain_flag(code)`: what a flag (N, L, H, LL, HH, A, AA) means. It answers from the table of flag codes the gateway emits, because the gateway serves no terminology endpoint.

```sh
cd mcp && python -m venv .venv && .venv/Scripts/pip install -r requirements.txt
.venv/Scripts/python -m labmcp                  # stdio
.venv/Scripts/python -m labmcp --http           # streamable HTTP at http://127.0.0.1:8090/mcp
.venv/Scripts/python -m pytest -q               # tests with the SDK's in-memory client
```

With the gateway and the MCP server running (`docker compose up --build` from the repo root, in another shell), the smoke check lists the tools and calls `search_patients`:

```sh
cd mcp && .venv/Scripts/python -m labmcp.smoke
```

The gateway URL comes from `GATEWAY_URL` (default `http://localhost:8080`).
Claude Desktop config for stdio:

```json
{"mcpServers": {"lab-gateway": {
  "command": "<path to mcp/.venv python>", "args": ["-m", "labmcp"],
  "cwd": "<path to mcp>", "env": {"GATEWAY_URL": "http://localhost:8080"}}}}
```

## The results report

`analytics/` sends 400 synthetic orders (956 results) through the gateway and reports on them in Power BI. The report shows abnormal-result rates by care unit and test, and order turnaround as a median, a P90 and the share within each unit's target. It is kept as a Power BI Project, with the model in TMDL and the report in PBIR, so the DAX and the visuals are reviewable text. `check_measures.py` recomputes every measure in Python, and DAX queries against the model matched all 40 values.

![Power BI report](analytics/powerbi/report.png)

## The lakehouse pipeline

`lakehouse/` loads the 956 synthetic results of `analytics/results.csv` into Delta tables with PySpark. All the data is synthetic.

- **Bronze** keeps each distinct input row as raw strings, with its batch number and a hash of the row. From a line with surplus fields it keeps only those that fit the header.
- **Silver** holds one typed row per `observation_id`, with the turnaround time in minutes.
- **Gold** holds two tables recomputed from silver: order turnaround (median, P90, share within target) by care unit, and the abnormal-result rate overall, by care unit and by test.

Loads are incremental `MERGE`s, so running a batch again changes no row. A row in silver is updated only by a batch with a higher number, one that re-sends it unchanged included, so replaying an old batch does not undo a correction.

A row that fails a check goes to a quarantine table with one reason: `wrong_field_count` (the line does not hold one field per header column, or holds an odd number of quote characters; checked first), `missing_key`, `unknown_care_unit`, `bad_status`, `bad_number`, `bad_timestamp`, `resulted_before_collected`, `flag_mismatch` or `conflicting_duplicate`. The rest of its batch still loads.

The second batch adds a column, `specimen_type`. The job adds it to the tables with `ALTER TABLE`, without automatic schema merging, and a column it does not know rejects the whole batch before anything is written.

The tests compare every gold row with `analytics/check_measures.py`, which computes the same measures in plain Python without Spark.

```bash
docker build -f lakehouse/Dockerfile -t lakehouse .
docker run --rm --network none lakehouse                              # tests
docker run --rm --network none lakehouse python run_job.py --demo     # batch 1, batch 2, batch 2 again
```

With no network the JVM logs `Could not determine local host name` at start-up; the run is unaffected.

**What ran where.** The build, the tests and the demo ran in local Docker. The `lakehouse` workflow runs the same build and test commands. `lakehouse/databricks.yml` defines the same job as a Databricks asset bundle; it has not been validated or run on Databricks, and no Databricks runtime has been tried.

## Geospatial coverage

`geo/` asks which municipalities of São Paulo state lie more than 30 km, in a straight line, from a lab collection point. The municipality boundaries are real and the population figures are projections for 2022; every collection point and order is **synthetic**, so the answer says nothing about real laboratories or patients. The work is a small tested package (`geo/geocoverage/`) and one executed notebook, [`geo/coverage.ipynb`](geo/coverage.ipynb), with the spatial join, the distances and a map that reads without colour.

```sh
docker build -t lab-geo geo
docker run --rm --network none lab-geo   # tests, including a fresh run of the notebook
```

Or, in a Python 3.13 virtual environment, from `geo/`: `pip install -r requirements.txt`, `python -m pytest`, and `python execute.py` to rewrite the notebook.

**Why this CRS.** Distances are measured in a Lambert conformal conic projection centred on the state, because one UTM zone does not cover it. The notebook compares it with UTM 22S, UTM 23S and EPSG:5880 against geodesic distances.

**Data.** Boundaries and projected population: IBGE via HDX, under CC BY-IGO. Sources, checksums and changes are in [`geo/DATA.md`](geo/DATA.md).

## Brazilian billing

`billing/` turns the 400 synthetic orders of the results report into TISS guides, the XML that Brazilian laboratories send to health plans to bill an exam. Each order becomes one SP/SADT guide, each test carries its TUSS procedure code, and each guide is validated against the ANS's own TISS 04.03.00 XSD before it is written.

```sh
cd billing
dotnet run --project src/Billing -- --orders ../analytics/results.csv --out out
# 400 orders, 400 guides written, 0 rejected
```

The beneficiaries, the laboratory and the health plan are synthetic and visibly fake, and the amounts are a fixed placeholder, not a price list. 21 xUnit tests cover the code mapping, the guides, the hash and a guide the schema rejects. Sources, versions and the licence of the ANS files are in [`billing/README.md`](billing/README.md).

## The ML module

`ml/` has three parts: a turnaround-risk model served behind FastAPI, a chest X-ray classifier that returns FHIR `DiagnosticReport` resources, and an R report on turnaround. All data is synthetic except the one public chest X-ray set cited below. Commands and details are in the READMEs of [`ml/turnaround/`](ml/turnaround/README.md), [`ml/imaging/`](ml/imaging/README.md) and [`ml/report/`](ml/report/README.md).

**Turnaround risk.** Out-of-fold 5-fold `StratifiedGroupKFold` grouped by patient, seed 42, on 400 synthetic orders of 80 patients (the split, seed and counts are in `ml/turnaround/metrics.json`):

| Model | ROC AUC | Brier | Log loss |
|---|---|---|---|
| Logistic regression | 0.739 | 0.197 | 0.576 |
| XGBoost | 0.704 | 0.221 | 0.638 |

Logistic regression has the lower Brier score, so it is the served model: `POST /predict` returns its risk with SHAP contributions, and the admin panel's Turnaround risk page calls it.

What it can and cannot claim:

- It is trained on synthetic orders drawn from a known generator, so it recovers that generator and says nothing about a real laboratory.
- It has four features. SHAP shows how the fitted model reaches a number, not what causes a delay.
- Logistic regression is at least as good as XGBoost here on every metric in the table.
- The out-of-fold AUC is modest. No clinical or operational validity is claimed.

**Chest X-ray classifier.** Frozen ImageNet MobileNetV2 features and a linear head, with a patient-grouped validation split. The threshold (0.092) is chosen on validation, and the dataset's own test set (624 images, 431 patients) is scored once. On it: ROC AUC 0.972 (95 % interval 0.960 to 0.983, bootstrap over test patients), sensitivity 1.000 and specificity 0.645, with 390 true positives, 83 false positives, 151 true negatives and no false negatives. Always answering pneumonia would score an accuracy of 0.625. Sensitivity 1.000 comes with specificity 0.645 at this threshold, and validation specificity was higher, so the threshold gives up much of it on the test set.

What it can and cannot claim:

- It is trained on paediatric frontal radiographs from one centre. It makes no claim for adults, other scanners or other projections.
- The test patients are independent of the training patients but come from the same source, so the numbers say nothing about another hospital.
- Scores on the imaging module's synthetic pictures demonstrate the pipeline only.
- Each prediction is returned as a FHIR `DiagnosticReport` marked as model output: "Model output, not a diagnosis." Its shape is checked by tests only; it has not been run through a FHIR validator.

**R report.** `ml/report/` renders distributions of turnaround by unit, per-unit confidence intervals and odds ratios with profile-likelihood confidence intervals, all on synthetic data, and CI renders it.

**Dataset and licence.** Kermany D, Goldbaum M, Cai W et al., *Identifying Medical Diagnoses and Treatable Diseases by Image-Based Deep Learning*, Cell 2018; 172(5):1122-1131, doi:10.1016/j.cell.2018.02.010. The data is Mendeley Data record `rscbjbr9sj`, version 3, DOI `10.17632/rscbjbr9sj.3`, licence CC BY 4.0. The record says the images are "made available for use in research only". This code is research and demonstration, not a medical device. No Kermany image is committed, only the split list and the numbers.

## The C parser

`c-parser/` holds an HL7 v2 parser in C99 with no heap allocation. `hl7_parse()`
indexes the segments in the caller's buffer, and `hl7_get()` returns a
pointer-and-length span for any field, repetition, component or
subcomponent. Unescaping is a separate step, `hl7_unescape()`, run only on
the values that need it. Like the C# parser, it reads the encoding
characters from MSH and numbers fields the standard way.

```sh
cd c-parser
make test     # 42 checks: the cases the C# parser tests cover
make asan     # the same tests under AddressSanitizer + UBSan
make bench    # throughput on the sample message
```

**Benchmark.** The workload is the same in all three languages: parse the
993-byte sample, then read MSH-10, PID-3.1, and OBX-3.1 and OBX-5 of every
OBX, one million times after a warm-up. All three ran in Linux containers on
the same 8-CPU Docker VM, 3 runs each:

| Parser | Median throughput | Per message |
|---|---|---|
| C (`c-parser/`, gcc 14 `-O2`) | 1.31 M msg/s | 0.76 µs |
| C# (`gateway/`, .NET 8 Release) | 217 k msg/s | 4.61 µs |
| Rust (`rust-hl7/`, rust:1.95 `--release`) | 262 k msg/s | 3.82 µs |

By the medians the C parser is about **6.05×** the C# parser's throughput
and 5.01× the Rust parser's, and the Rust parser is 1.21× the C# parser's.
The work is not identical. The C# parser splits every segment into strings
and unescapes each value it returns, while the C parser copies nothing and
unescapes only on request. The Rust parser allocates a `Vec` of lines and
of segments and, per segment, a `Vec` of field slices; it returns each value
as a `Cow`, owned only when unescaping changes the text. The C# side is
`gateway/bench/`.

### Measured numbers

- Hardware: the host is an Intel Core i7-10750H @ 2.60GHz with 17002713088
  bytes of RAM, running Windows with Docker Desktop. The Docker VM reports 8
  CPUs and 4110442496 bytes of memory. In each container `nproc` said 8 and
  the CPU model line was `Intel(R) Core(TM) i7-10750H CPU @ 2.60GHz`.
- Images and flags: `gcc:14` (gcc (GCC) 14.4.0; `-std=c11 -O2`),
  `mcr.microsoft.com/dotnet/sdk:8.0` (dotnet 8.0.428; Release) and
  `rust:1.95` (rustc 1.95.0; `opt-level = 3`).
- Workload: the 993-byte synthetic sample, 1,000,000 messages after a
  100,000-message warm-up, reading MSH-10, PID-3.1, and OBX-3.1 and OBX-5 of
  every OBX.
- Runs: 3 per language, back to back, one container per language, the
  containers one at a time, on a Windows host running the Docker VM with
  nothing else running. The 1-minute load average read before each group was
  0.59 (C), 0.70 (C#) and 0.65 (Rust).

| Parser | Run 1 | Run 2 | Run 3 | Median | Spread |
|---|---|---|---|---|---|
| C | 1307796 | 1312194 | 1319011 | 1312194 msg/s | 0.9% |
| C# | 217005 | 213790 | 217389 | 217005 msg/s | 1.7% |
| Rust | 259199 | 261877 | 262955 | 261877 msg/s | 1.4% |

Spread is (max - min) / median. The numbers are throughput on one machine under Docker, not a ranking of the languages.

## The Rust validator

`rust-hl7/` holds an HL7 v2 parser and an ORU^R01 validator in Rust that gives
the verdicts of the gateway's validator. The gateway stays the authority. One
fixture table, `gateway/tests/LabGateway.Tests/Fixtures/validator-cases.json`
(51 cases), is read by the gateway's C# test, by `cargo test` and by a Node
test of the built WebAssembly module, so the three answer alike on every case
in it. The table is a regression guard over its cases, not a proof of parity
beyond them.

```sh
cd rust-hl7
cargo test                                  # unit tests and the fixture table
cargo clippy --all-targets -- -D warnings
cd ..
wasm-pack build rust-hl7 --target web --release --out-dir pkg --out-name hl7_validator
node --test "rust-hl7/js/*.test.mjs"        # the same 51 cases through the WebAssembly module
```

The module exports `validate_oru(text)`, which returns the verdict as a JSON
string: `AA` (accepted), `AE` (validation issues) or `AR` (parse error). The
clinic panel's upload form runs it in the browser and shows the errors before
posting; the gateway's own check still decides, and the form posts as before
when the module cannot load. To build it into the panel:

```sh
wasm-pack build rust-hl7 --target web --release --out-dir ../admin-panel/public/wasm --out-name hl7_validator
```

`src/bin/bench.rs` runs the same workload as `c-parser/bench.c` and
`gateway/bench/` (`cargo run --release --bin bench`). The benchmark table and
"Measured numbers" in [The C parser](#the-c-parser) give its numbers, from a
run in the same Linux container.

CI is `.github/workflows/rust-hl7.yml`.

## The results graph

`graph/` projects the gateway's FHIR patients and results into Neo4j. A projector reads the gateway's FHIR API and `MERGE`s nodes and relationships, so a replay changes nothing. Two Cypher queries read the graph: `shared-abnormal` lists the analytes at least two patients have an abnormal result of, and `trend` lists one patient's results of one analyte, oldest first.

```mermaid
flowchart LR
    Patient -->|HAS_ORDER| Order
    Order -->|CONTAINS| Observation
    Patient -->|HAS_RESULT| Observation
    Observation -->|OF_ANALYTE| Analyte
```

The compose demo starts Neo4j and the projector beside the gateway, posts the two synthetic samples and queries the graph (browser at http://localhost:7474, login `neo4j` / `labgraph-demo`, local demo credentials). All data is synthetic.

```sh
docker compose up --build neo4j gateway graph
curl -fsS -X POST --data-binary @gateway/samples/oru_r01_cbc_glucose.hl7 http://localhost:8080/hl7/oru -o /dev/null
curl -fsS -X POST --data-binary @graph/samples/oru_second_patient.hl7 http://localhost:8080/hl7/oru -o /dev/null
docker compose run --rm graph query shared-abnormal
docker compose run --rm graph query trend pat-SYNTHMRN-SYN000123 777-3
```

The projector runs every 5 s, so the queries answer within a few seconds of the posts. `shared-abnormal` printed:

```json
[
  {
    "loinc": "718-7",
    "name": "Hemoglobin [Mass/volume] in Blood",
    "patients": 2,
    "patient_ids": [
      "pat-SYNTHMRN-SYN000123",
      "pat-SYNTHMRN-SYN000456"
    ]
  },
  {
    "loinc": "777-3",
    "name": "Platelets [#/volume] in Blood by Automated count",
    "patients": 2,
    "patient_ids": [
      "pat-SYNTHMRN-SYN000123",
      "pat-SYNTHMRN-SYN000456"
    ]
  }
]
```

and `trend` printed:

```json
[
  {
    "time": "2026-11-30T12:00:00-03:00",
    "value": 452,
    "unit": "10*3/uL",
    "flag": "H"
  }
]
```

The tests in `graph/tests/` wipe the database they point at, so aim them only at a throwaway Neo4j with the demo credentials. CI is `.github/workflows/graph.yml`.

## The Java API

`java-api/` is a Spring Boot 3.5 (Java 21) REST API over PostgreSQL for the same lab-results scenario: patients, analytes with reference ranges, and results whose L/N/H flag the server computes on insert. Spring Data JPA and Hibernate map the tables, Flyway owns the schema and a synthetic seed, and two native SQL queries answer the abnormal rate per analyte (JOIN, GROUP BY, HAVING) and the latest result per patient and analyte (`DISTINCT ON`). The README of the module quotes the queries and the two indexes with the query each one serves.

```sh
docker compose -f java-api/compose.yaml up --build
curl -s localhost:8084/api/patients/1/latest
```

Errors are RFC 7807 problem responses. JUnit 5 unit tests (`@WebMvcTest` slices, the flag rule) and integration tests over a real PostgreSQL (Testcontainers, or `TEST_DATABASE_URL`) run with `mvn verify`; CI is `.github/workflows/java-api.yml`. There is no authentication in this module. All data is synthetic. See [`java-api/README.md`](java-api/README.md).

## License

MIT, see [LICENSE](LICENSE).
