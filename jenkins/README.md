# jenkins

A declarative `Jenkinsfile` that builds, tests and reports coverage for [`billing/`](../billing/) (.NET) and [`java-api/`](../java-api/) (Spring Boot, Maven) on a Jenkins controller started locally from `jenkins/jenkins:lts`. Both are projects GitHub Actions already runs (`billing.yml`, the `java-api` workflow); this module runs the same code on Jenkins, so it is built by two CI systems. The controller image adds the .NET 8 SDK and Maven (the base image ships Temurin JDK 21), and its job and admin user come from Configuration as Code, so nothing is clicked together.

Every record is synthetic: `billing/` reads the synthetic `analytics/results.csv`, and the pipeline only copies it.

## Reproduce

From the repository root, with Docker running:

```sh
bash jenkins/run.sh              # billing (default)
bash jenkins/run.sh java-api     # java-api
```

It builds the image, starts the controller on `127.0.0.1:8088` with a random admin password, triggers the job named by the argument, waits for it, prints one line per stage, the build result, the test counts and the line coverage, then removes the container and its volume. It exits 0 only when the build is `SUCCESS`. `KEEP=1 bash jenkins/run.sh` leaves the controller up and prints the password. The first run downloads the plugins, the SDK and the NuGet packages (about 10 minutes); a later run reuses the image layers.

Each project has its own job (`billing`, `java-api`) with a `PROJECT` choice parameter whose default is that job's own project; the `Jenkinsfile` reads `PROJECTS[PROJECT]`. To add another module, add one entry to `PROJECTS` (inputs, build, test and result patterns), publish it in `publishReports`, and add its name to the job list in `casc.yaml`.

## What the pipeline does

| Stage | Does |
|---|---|
| | `billing` | `java-api` |
|---|---|---|
| `Sources` | copies `billing/` and `analytics/results.csv` from the read-only `/repo` mount into the workspace, without `bin`, `obj` or `TestResults` | copies `java-api/`, without `target` |
| `Build` | `dotnet build -c Release` | `mvn -B -q -DskipTests package` |
| `Test` | `dotnet test` with the TRX logger and coverlet's cobertura collector | `mvn -B test`: surefire runs the `*Test` classes, JaCoCo writes `target/site/jacoco/jacoco.xml` |
| `Report` | publishes the TRX results (xunit plugin, MSTest), records cobertura coverage (Coverage plugin, `recordCoverage`) and archives both files | publishes the surefire XML (xunit plugin, JUnit), records JaCoCo coverage and archives both files |

The `java-api` integration tests (`*IT`, failsafe, PostgreSQL through Testcontainers) do not run here: the controller container has no Docker socket and no database. They run in the GitHub Actions `java-api` workflow; the Jenkins run covers the unit tests only, so its line coverage is low.

A failing test turns `Test` red and the build `FAILURE`; the reports are still published from `post { failure }` on `Test`.

## Measured run

One run of `bash jenkins/run.sh` on Docker Desktop (Windows), each reading taken from the controller of that run.

| Reading | Value | Read with |
|---|---|---|
| Jenkins | 2.580.3 | `X-Jenkins` header of `/api/json` |
| `workflow-aggregator` | 608.v67378e9d3db_1 | `jenkins-plugin-cli --list` in the container |
| `configuration-as-code` | 2160.v83dd55ee0c65 | same |
| `job-dsl` | 3759.v91c1108cc4dd | same |
| `coverage` | 4.3664.v9284a_2f2f93a_ | same |
| `xunit` | 3.1.7 | same |
| `timestamper` | 1042.v7996c05c9c96 | same |
| `pipeline-stage-view` | 2.41 | same |
| .NET SDK | 8.0.428 | the `dotnet build` log |
| Tests | 21 total, 21 passed, 0 failed | `<Counters>` of the `.trx` file |
| Line coverage | 94.28% (280 of 297 lines) | Coverage plugin, `/job/billing/lastBuild/coverage/api/json`; the cobertura `line-rate` reads 0.9427 |

Stages, from `/job/billing/lastBuild/wfapi/describe` (the `stage` lines `run.sh` prints):

| Stage | Status | Duration |
|---|---|---|
| `Sources` | SUCCESS | 3527 ms |
| `Build` | SUCCESS | 86075 ms |
| `Test` | SUCCESS | 25998 ms |
| `Report` | SUCCESS | 11018 ms |

`build SUCCESS` from `/job/billing/lastBuild/api/json`. The `Build` time includes the NuGet restore, which is network-bound.

A control: with the parser check in `billing/src/Billing/TussMap.cs` inverted, 16 of the 21 tests fail, `Test` reads `FAILED`, the build is `FAILURE`; the console says `Stage "Report" skipped due to earlier failure(s)`, though `wfapi` also names `Report` `FAILED` (1302 ms) and `run.sh` exits non-zero. The pipeline gates on the tests.

## Measured run: `java-api`

One run of `bash jenkins/run.sh java-api`, same machine and image build as above, same machine as above.

| Reading | Value | Read with |
|---|---|---|
| JDK | Temurin 21.0.13 | `java -version` in `jenkins/jenkins:lts` |
| JaCoCo | 0.8.13 | `jacoco-maven-plugin` version pinned in `java-api/pom.xml` |
| Tests | 10 total, 10 passed, 0 failed | `/job/java-api/lastBuild/testReport/api/json` |
| Line coverage | 18.99% (unit tests only) | Coverage plugin, `/job/java-api/lastBuild/coverage/api/json` |

| Stage | Status | Duration |
|---|---|---|
| `Sources` | SUCCESS | 878 ms |
| `Build` | SUCCESS | 111969 ms |
| `Test` | SUCCESS | 36699 ms |
| `Report` | SUCCESS | 2465 ms |

`build SUCCESS`. The `Build` time includes the Maven dependency download. The coverage is low because the end-to-end API tests (`LabApiIT`) need PostgreSQL and run only in GitHub Actions.

A control: with one assertion in `FlagClassifierTest` changed to expect the wrong flag, 9 of 10 tests pass and 1 fails, `Test` reads `FAILED`, `Report` reads `FAILED` (394 ms), the build is `FAILURE` and `run.sh` exits non-zero.

## How it is wired

- `Dockerfile`: `jenkins/jenkins:lts` plus the .NET 8 SDK (invariant globalization, so no ICU package), Maven from the Debian package (the base image's Temurin JDK 21 is the JDK) and the plugins in `plugins.txt`, installed without versions, so they resolve to the latest at build time.
- `casc.yaml`: the `admin` user with its password read from the `JENKINS_ADMIN_PASSWORD` environment variable, and a Job DSL script that creates the `billing` and `java-api` pipeline jobs.
- Both jobs are inline: their script is the text of `jenkins/Jenkinsfile`, read at controller start from the mounted checkout, and it runs in the Groovy sandbox without further approval.
- `compose.yaml`: port 8088 on `127.0.0.1` only (8080 is the gateway's), the checkout mounted read-only at `/repo`, a named volume for `/var/jenkins_home`.

## Honest limits

- A local controller only: one container, built-in executors, no remote agent.
- No webhook or poll trigger; `run.sh` starts the build.
- The job is inline, not "Pipeline from SCM", because the repository is private and a mount needs no remote or credential.
- Plugin versions are not pinned; the table above is what one run resolved.
- No stage-view screenshot: the stage table is the evidence.
- Only `billing/` and `java-api/` are wired.
- `java-api/` runs its unit tests only; the integration tests and their coverage stay in GitHub Actions.
